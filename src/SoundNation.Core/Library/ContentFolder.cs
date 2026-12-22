using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Library;

/// <summary>
/// A folder of files that never change and are named by the SHA-256 of their content, so the same content
/// is stored once. What the library's folders for sounds and for pictures have in common.
/// </summary>
/// <remarks>All members can be called from any thread.</remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore has no handle to free unless its wait handle is used, and the library closes the store while an import may still be waiting.")]
internal sealed class ContentFolder
{
    private const int HashLength = 64;
    private const string TempPrefix = ".import-";
    private const string TempSuffix = ".tmp";
    private const int CopyBufferBytes = 128 * 1024;

    private readonly string _directory;
    private readonly LibraryReadOnlyReason _readOnlyReason;
    private readonly Action<string> _log;

    // Files being stored right now, by file name. Two of the same content share an entry, so one that
    // fails cannot delete the file the other is about to use.
    private readonly Lock _heldGate = new();
    private readonly Dictionary<string, HeldFile> _held = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _commitGate = new(1, 1);
    private bool _closed;

    /// <param name="directory">The folder. Created when the first file is stored.</param>
    /// <param name="readOnlyReason">Why nothing may be stored, if so.</param>
    /// <param name="log">Records an event.</param>
    public ContentFolder(string directory, LibraryReadOnlyReason readOnlyReason, Action<string> log)
    {
        _directory = directory;
        _readOnlyReason = readOnlyReason;
        _log = log;
    }

    /// <summary>
    /// Gets whether a text is a hash as this folder writes it: 64 lower-case hexadecimal digits.
    /// </summary>
    public static bool IsHash([NotNullWhen(true)] string? text) =>
        text is { Length: HashLength } && text.All(char.IsAsciiHexDigitLower);

    /// <summary>
    /// Opens a file for reading.
    /// </summary>
    public static FileStream OpenRead(string path, FileShare share) =>
        new(path, FileMode.Open, FileAccess.Read, share, bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>
    /// Gets the SHA-256 of a file.
    /// </summary>
    public static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        var stream = OpenRead(path, FileShare.Read);
        await using (stream.ConfigureAwait(false))
        {
            return (await HashAsync(stream, copyTo: null, cancellationToken).ConfigureAwait(false)).Hash;
        }
    }

    /// <summary>
    /// Gets the path of a stored file. The caller makes sure that the name is a checked hash and a known
    /// extension.
    /// </summary>
    public string PathOf(string fileName) => Path.Combine(_directory, fileName);

    /// <summary>
    /// Copies a stream into the folder. If the content is there already, that file is checked against its
    /// name and replaced if it is damaged.
    /// </summary>
    /// <param name="source">The content.</param>
    /// <param name="describe">Turns the hash and the length into the caller's description and the file
    /// name. May throw to give the content up.</param>
    /// <param name="stored">Called when the verified file is in place. Returns whether something uses it already.</param>
    /// <param name="cancellationToken">Cancels the copy; nothing is left behind.</param>
    /// <returns>The description and what was done. The file is held until <see cref="Release"/>.</returns>
    public async Task<(T File, MediaStoreOutcome Outcome)> StoreAsync<T>(
        Stream source,
        Func<string, long, (T File, string FileName)> describe,
        Func<T, bool> stored,
        CancellationToken cancellationToken)
    {
        ThrowIfReadOnlyOrClosed();
        Directory.CreateDirectory(_directory);
        var tempPath = Path.Combine(_directory, $"{TempPrefix}{Guid.NewGuid():N}{TempSuffix}");
        try
        {
            string hash;
            long length;
            var target = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.Asynchronous);
            await using (target.ConfigureAwait(false))
            {
                (hash, length) = await HashAsync(source, target, cancellationToken).ConfigureAwait(false);
                // The rename must not reach the disk before the data does.
                target.Flush(flushToDisk: true);
            }

            var (file, fileName) = describe(hash, length);

            // Held before looking for the file, so an import that gives up cannot delete it in between.
            Hold(fileName);
            try
            {
                var outcome = await CommitAsync(tempPath, fileName, hash, length, cancellationToken).ConfigureAwait(false);
                if (stored(file))
                {
                    // Something was missing exactly this file.
                    TryKeep(fileName);
                }

                return (file, outcome);
            }
            catch
            {
                Release(fileName);
                throw;
            }
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    /// Marks a file as used, so it stays when it is released.
    /// </summary>
    /// <returns>Whether the file is held.</returns>
    public bool TryKeep(string fileName)
    {
        lock (_heldGate)
        {
            if (!_held.TryGetValue(fileName, out var file))
            {
                return false;
            }

            file.DeleteWhenReleased = false;
            return true;
        }
    }

    /// <summary>
    /// Gives a held file up. One that was new and that nothing uses is deleted with its last holder.
    /// </summary>
    public void Release(string fileName)
    {
        lock (_heldGate)
        {
            var file = _held[fileName];
            if (--file.Holders > 0)
            {
                return;
            }

            _held.Remove(fileName);
            if (file.DeleteWhenReleased && !_closed)
            {
                // Under the lock, so an import of the same content that starts now sees it gone.
                TryDelete(PathOf(fileName));
            }
        }
    }

    /// <summary>
    /// Deletes the files nothing refers to, and what interrupted imports left. Called only while the
    /// library is being opened, when no import can be running.
    /// </summary>
    /// <param name="isUnused">Tells whether a file with this name is one of this folder's and nothing uses
    /// it, or <see langword="null"/> to keep every stored file. A name this program does not give must
    /// never count as unused: someone else put that file here.</param>
    /// <returns>How many stored files were deleted.</returns>
    public int Sweep(Func<string, bool>? isUnused)
    {
        var deleted = 0;
        foreach (var path in ListFiles())
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith(TempPrefix, StringComparison.Ordinal) && name.EndsWith(TempSuffix, StringComparison.Ordinal))
            {
                TryDelete(path);
            }
            else if (isUnused?.Invoke(name) == true && TryDelete(path))
            {
                deleted++;
            }
        }

        return deleted;
    }

    /// <summary>
    /// Stops storing and deleting files, before another copy of the program may own the folder.
    /// </summary>
    public void Close()
    {
        lock (_heldGate)
        {
            _closed = true;
        }
    }

    /// <summary>
    /// Throws if nothing can be stored.
    /// </summary>
    public void ThrowIfReadOnlyOrClosed()
    {
        if (_readOnlyReason != LibraryReadOnlyReason.None)
        {
            throw new LibraryReadOnlyException(_readOnlyReason);
        }

        lock (_heldGate)
        {
            ObjectDisposedException.ThrowIf(_closed, typeof(SoundLibrary));
        }
    }

    private static async Task<(string Hash, long Length)> HashAsync(Stream source, Stream? copyTo, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[CopyBufferBytes];
        var length = 0L;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return (Convert.ToHexStringLower(hash.GetHashAndReset()), length);
            }

            hash.AppendData(buffer, 0, read);
            length += read;
            if (copyTo is not null)
            {
                await copyTo.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<bool> IsIntactAsync(string path, string hash, long length, CancellationToken cancellationToken)
    {
        try
        {
            return new FileInfo(path).Length == length
                && await HashFileAsync(path, cancellationToken).ConfigureAwait(false) == hash;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It cannot be read, so it is no use as it is. Replacing it by the same content is harmless.
            return false;
        }
    }

    private async Task<MediaStoreOutcome> CommitAsync(string tempPath, string fileName, string hash, long length, CancellationToken cancellationToken)
    {
        var path = PathOf(fileName);
        await _commitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var outcome = MediaStoreOutcome.New;
            if (File.Exists(path))
            {
                outcome = await IsIntactAsync(path, hash, length, cancellationToken).ConfigureAwait(false)
                    ? MediaStoreOutcome.AlreadyStored
                    : MediaStoreOutcome.ReplacedDamaged;
            }

            // Checked again, because copying a large file takes a while.
            ThrowIfReadOnlyOrClosed();
            if (outcome != MediaStoreOutcome.AlreadyStored)
            {
                await FileRetry.RunAsync(() => File.Move(tempPath, path, overwrite: true)).ConfigureAwait(false);
            }

            if (outcome == MediaStoreOutcome.New)
            {
                lock (_heldGate)
                {
                    _held[fileName].DeleteWhenReleased = true;
                }
            }

            return outcome;
        }
        finally
        {
            _commitGate.Release();
        }
    }

    private void Hold(string fileName)
    {
        lock (_heldGate)
        {
            if (!_held.TryGetValue(fileName, out var file))
            {
                _held.Add(fileName, file = new HeldFile());
            }

            file.Holders++;
        }
    }

    private string[] ListFiles()
    {
        try
        {
            return Directory.GetFiles(_directory);
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log($"The {Path.GetFileName(_directory)} folder could not be listed: {exception.GetType().Name}.");
            return [];
        }
    }

    private bool TryDelete(string path)
    {
        try
        {
            // Does nothing when the file is not there.
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Harmless: the sweep tries again the next time the library is opened.
            _log($"{Path.GetFileName(path)} in {Path.GetFileName(_directory)} could not be deleted: {exception.GetType().Name}.");
            return false;
        }
    }

    private sealed class HeldFile
    {
        public int Holders { get; set; }

        public bool DeleteWhenReleased { get; set; }
    }
}
