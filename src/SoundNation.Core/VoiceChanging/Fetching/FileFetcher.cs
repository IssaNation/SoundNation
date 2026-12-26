using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace SoundNation.Core.VoiceChanging.Fetching;

/// <summary>
/// Downloads files of which every byte is known, and goes on where a download broke off.
/// </summary>
/// <remarks>A file is only finished when its size and its SHA256 are right. Until then it is worth nothing but the time it saves.</remarks>
/// <param name="client">Makes the requests. It has no time limit of its own, because that would be one for a whole
/// file; see <see cref="CreateClient"/>.</param>
/// <param name="time">The clock.</param>
public sealed class FileFetcher(HttpClient client, TimeProvider? time = null)
{
    // Large enough that its progress is not told a thousand times a second.
    private const int BufferBytes = 1 << 18;

    // A connection that gives this much between two breaks is worth going on with. Others are given up after a while.
    private const long GoodProgress = 16 << 20;

    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Gets how long a server may say nothing.</summary>
    internal static TimeSpan SilenceLimit { get; } = TimeSpan.FromSeconds(45);

    /// <summary>Gets how long to wait before each new try. After the last one it is given up.</summary>
    internal static IReadOnlyList<TimeSpan> Pauses { get; } = [.. new[] { 1, 3, 10, 20, 30, 60 }.Select(seconds => TimeSpan.FromSeconds(seconds))];

    /// <summary>
    /// Makes what the requests go through. They say that they are from SoundNation, and nothing else about it or the user.
    /// </summary>
    public static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(20),
        };
        return new(handler) { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("SoundNation", null) } } };
    }

    /// <summary>
    /// Downloads a file, or what is missing of it.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="path">Where it goes. What is there already is taken for its beginning.</param>
    /// <param name="progress">Gets how many bytes of it are there, on any thread. That can go back when the beginning was wrong.</param>
    /// <param name="cancellation">Ends it. What is there stays for the next time.</param>
    /// <exception cref="FetchException">It could not be downloaded. What is there stays, unless it is wrong.</exception>
    public async Task FetchAsync(RemoteFile file, string path, Action<long>? progress, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var target = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (target.ConfigureAwait(false))
            {
                using var download = new Download(file, target, progress);
                await download.TakeWhatIsThereAsync(cancellation).ConfigureAwait(false);
                if (await CompleteAsync(download, cancellation).ConfigureAwait(false))
                {
                    return;
                }

                // Some of it was from another time. If all of it is from now, it is another file than it should be.
                var isAllNew = download.IsAllNew;
                download.Restart();
                if (isAllNew || !await CompleteAsync(download, cancellation).ConfigureAwait(false))
                {
                    download.Restart();
                    throw new FetchException(FetchProblem.Changed, $"The file from {Host(file)} is not the one that it should be.");
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw FetchException.FromDisk(exception);
        }
    }

    private static string Host(RemoteFile file) => new Uri(file.Url).Host;

    private async Task<bool> CompleteAsync(Download download, CancellationToken cancellation)
    {
        // What was there once and had to be fetched again is no progress.
        var (tries, most) = (0, download.Position);
        while (!download.IsComplete)
        {
            try
            {
                await ReceiveAsync(download, cancellation).ConfigureAwait(false);
            }
            catch (BrokenException broken)
            {
                if (download.Position - most >= GoodProgress)
                {
                    tries = 0;
                }

                if (tries == Pauses.Count)
                {
                    throw new FetchException(FetchProblem.Connection, $"The download from {Host(download.File)} broke off: {broken.Message}", broken.InnerException);
                }

                most = Math.Max(most, download.Position);
                var pause = Pauses[tries++];
                await Task.Delay(broken.Wait > pause ? broken.Wait : pause, _time, cancellation).ConfigureAwait(false);
            }
        }

        return download.HasRightHash();
    }

    // One request. It ends when the file is complete, and with a BrokenException when it is worth another try.
    private async Task ReceiveAsync(Download download, CancellationToken cancellation)
    {
        using var silence = new CancellationTokenSource(SilenceLimit, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellation, silence.Token);
        using var request = new HttpRequestMessage(HttpMethod.Get, download.File.Url);
        if (download.Position > 0)
        {
            request.Headers.Range = new RangeHeaderValue(download.Position, null);
        }

        using var response = await AskAsync(() => client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, either.Token), cancellation).ConfigureAwait(false);
        Check(response, download);
        if (response.StatusCode == HttpStatusCode.OK && download.Position > 0)
        {
            // The server sends all of it, whatever it was asked for.
            download.Restart();
        }

        var content = await AskAsync(() => response.Content.ReadAsStreamAsync(either.Token), cancellation).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            var buffer = new byte[BufferBytes];
            while (!download.IsComplete)
            {
                silence.CancelAfter(SilenceLimit);
                var read = await AskAsync(() => content.ReadAsync(buffer, either.Token).AsTask(), cancellation).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new BrokenException("it ended too early.");
                }

                // The disk may take its time.
                silence.CancelAfter(Timeout.InfiniteTimeSpan);
                await download.AppendAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
            }
        }
    }

    private static void Check(HttpResponseMessage response, Download download)
    {
        var host = Host(download.File);
        switch (response.StatusCode)
        {
            case HttpStatusCode.OK:
                if (response.Content.Headers.ContentLength is { } length && length != download.File.Size)
                {
                    throw new FetchException(FetchProblem.Changed, $"The file from {host} has {length} bytes and not {download.File.Size}.");
                }

                break;
            case HttpStatusCode.PartialContent when response.Content.Headers.ContentRange is { From: { } from } range && from == download.Position:
                if (range.Length is { } total && total != download.File.Size)
                {
                    throw new FetchException(FetchProblem.Changed, $"The file from {host} has {total} bytes and not {download.File.Size}.");
                }

                break;
            case HttpStatusCode.PartialContent or HttpStatusCode.RequestedRangeNotSatisfiable:
                download.Restart();
                throw new BrokenException("the server sent another part of the file.");
            case HttpStatusCode.ProxyAuthenticationRequired:
                throw new FetchException(FetchProblem.Proxy, "The proxy wants a name and a password.");
            case HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError:
                throw new BrokenException($"the server answered {(int)response.StatusCode}.") { Wait = GetWait(response) };
            default:
                throw new FetchException(FetchProblem.Gone, $"The server {host} answered {(int)response.StatusCode}.");
        }
    }

    private static TimeSpan GetWait(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is not { } wait ? TimeSpan.Zero : wait < LongestWait ? wait : LongestWait;

    // Whatever goes wrong in here is the connection, not the disk, although some of it is an IOException too.
    private static async Task<T> AskAsync<T>(Func<Task<T>> ask, CancellationToken cancellation)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ProxyAuthenticationRequired)
        {
            throw new FetchException(FetchProblem.Proxy, "The proxy wants a name and a password.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new BrokenException(exception is HttpRequestException { HttpRequestError: var error } ? $"{error}." : $"{exception.GetType().Name}.", exception);
        }
        catch (OperationCanceledException exception) when (!cancellation.IsCancellationRequested)
        {
            throw new BrokenException("the server said nothing for too long.", exception);
        }
    }

    /// <summary>The connection broke, which is worth another try.</summary>
    private sealed class BrokenException(string message, Exception? innerException = null) : Exception(message, innerException)
    {
        /// <summary>Gets how long the server wants to be left alone.</summary>
        public TimeSpan Wait { get; init; }
    }

    /// <summary>What is there of a file.</summary>
    private sealed class Download(RemoteFile file, FileStream target, Action<long>? progress) : IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public RemoteFile File => file;

        public long Position { get; private set; }

        public bool IsComplete => Position == file.Size;

        /// <summary>Gets a value indicating whether nothing is from an earlier time.</summary>
        public bool IsAllNew { get; private set; } = true;

        public async Task TakeWhatIsThereAsync(CancellationToken cancellation)
        {
            if (target.Length > file.Size)
            {
                target.SetLength(0);
            }

            var buffer = new byte[BufferBytes];
            while (await target.ReadAsync(buffer, cancellation).ConfigureAwait(false) is > 0 and var read)
            {
                IsAllNew = false;
                Count(buffer.AsSpan(0, read));
            }
        }

        public async Task AppendAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellation)
        {
            if (bytes.Length > file.Size - Position)
            {
                throw new FetchException(FetchProblem.Changed, $"The file from {Host(file)} has more than {file.Size} bytes.");
            }

            await target.WriteAsync(bytes, cancellation).ConfigureAwait(false);
            Count(bytes.Span);
        }

        public bool HasRightHash() => Convert.ToHexStringLower(_hash.GetHashAndReset()) == file.Sha256;

        public void Restart()
        {
            target.SetLength(0);
            _hash.GetHashAndReset();
            (Position, IsAllNew) = (0, true);
            progress?.Invoke(0);
        }

        public void Dispose() => _hash.Dispose();

        private void Count(ReadOnlySpan<byte> bytes)
        {
            _hash.AppendData(bytes);
            Position += bytes.Length;
            progress?.Invoke(Position);
        }
    }
}
