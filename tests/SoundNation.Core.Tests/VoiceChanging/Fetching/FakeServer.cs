using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging.Fetching;

/// <summary>
/// Gives files as a server on the internet does, without a network.
/// </summary>
internal sealed class FakeServer : HttpMessageHandler
{
    private readonly Dictionary<string, byte[]> _files = [];

    /// <summary>Gets what was asked for: the end of the address, and where to begin.</summary>
    public List<(string Name, long From)> Requests { get; } = [];

    /// <summary>Gets or sets what answers instead, for the requests that it does not leave to the server.</summary>
    public Func<HttpRequestMessage, byte[], HttpResponseMessage?>? Instead { get; set; }

    /// <summary>Gets or sets after how many bytes an answer breaks off.</summary>
    public long? BreaksAfter { get; set; }

    public RemoteFile Add(string name, byte[] content)
    {
        var url = $"https://example.org/{name}";
        _files[url] = content;
        return new(url, content.Length, Convert.ToHexStringLower(SHA256.HashData(content)));
    }

    public static HttpResponseMessage Give(byte[] content, long from = 0, long? breaksAfter = null)
    {
        var rest = content[(int)from..];
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = new StreamContent(breaksAfter is { } bytes && bytes < rest.Length ? new BreakingStream(rest, (int)bytes) : new MemoryStream(rest)),
        };
        response.Content.Headers.ContentLength = rest.Length;
        if (from > 0)
        {
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, content.Length - 1, content.Length);
        }

        return response;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var url = request.RequestUri!.AbsoluteUri;
        var from = request.Headers.Range?.Ranges.Single().From ?? 0;
        Requests.Add((request.RequestUri.AbsolutePath[1..], from));
        return Task.FromResult(!_files.TryGetValue(url, out var content) ? new HttpResponseMessage(HttpStatusCode.NotFound) : Instead?.Invoke(request, content) ?? Give(content, from, BreaksAfter));
    }

    private sealed class BreakingStream(byte[] content, int length) : MemoryStream(content, 0, length)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            await base.ReadAsync(buffer, cancellationToken) is > 0 and var read ? read : throw new HttpIOException(HttpRequestError.ResponseEnded);
    }
}

/// <summary>
/// A clock on which every pause is over at once, but a server never says nothing for too long unless a test wants that.
/// </summary>
internal sealed class ImpatientTime : TimeProvider
{
    /// <summary>Gets the pauses there were.</summary>
    public List<TimeSpan> Pauses { get; } = [];

    /// <summary>Gets or sets a value indicating whether the servers are given up at once.</summary>
    public bool IsSilent { get; set; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime == FileFetcher.SilenceLimit)
        {
            var timer = new SilenceTimer(base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period), IsSilent);
            timer.Change(dueTime, period);
            return timer;
        }

        Pauses.Add(dueTime);
        return base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    private sealed class SilenceTimer(ITimer timer, bool isSilent) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) =>
            timer.Change(isSilent && dueTime == FileFetcher.SilenceLimit ? TimeSpan.FromMilliseconds(20) : Timeout.InfiniteTimeSpan, period);

        public void Dispose() => timer.Dispose();

        public ValueTask DisposeAsync() => timer.DisposeAsync();
    }
}
