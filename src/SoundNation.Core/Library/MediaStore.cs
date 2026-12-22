using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Library;

/// <summary>
/// The library's folder of imported sound files. Each file is named by the SHA-256 of its content and
/// never changes, so the same file imported twice is stored once.
/// </summary>
/// <remarks>
/// Get it from <see cref="SoundLibrary.Media"/>. All members can be called from any thread.
/// </remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore has no handle to free unless its wait handle is used, and the library closes the store while an import may still be waiting.")]
public sealed class MediaStore
{
    private const string TempPrefix = ".import-";
    private const string TempSuffix = ".tmp";
    private const int CopyBufferBytes = 128 * 1024;

    private readonly string _directory;
    private readonly LibraryReadOnlyReason _readOnlyReason;
    private readonly Func<SoundMedia, bool> _stored;
    private readonly Action<string> _log;

    // Files being imported right now, by file name. Two imports of the same content share an entry, so
    // one that fails cannot delete the file the other is about to use.
    private readonly Lock _heldGate = new();
    private readonly Dictionary<string, HeldFile> _held = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _commitGate = new(1, 1);
    private bool _closed;

    /// <param name="directory">The media folder. Created by the first import.</param>
    /// <param name="readOnlyReason">Why nothing may be stored, if so.</param>
    /// <param name="stored">Called when a verified file is in place. Returns whether a sound uses it already.</param>
    /// <param name="log">Records an event.</param>
    internal MediaStore(string directory, LibraryReadOnlyReason readOnlyReason, Func<SoundMedia, bool> stored, Action<string> log)
    {
        _directory = directory;
        _readOnlyReason = readOnlyReason;
        _stored = stored;
        _log = log;
    }

    /// <summary>
    /// Copies a file into the media folder. The original is only read. If the content is there already,
    /// that file is checked against its name and replaced if it is damaged.
    /// </summary>
    /// <param name="sourcePath">The file to copy.</param>
    /// <param name="cancellationToken">Cancels the copy; nothing is left behind.</param>
    /// <returns>The stored file. Dispose it after adding the sound, or to give the file up.</returns>
    /// <exception cref="NotSupportedException">The file's extension is not in <see cref="MediaFormats"/>.</exception>
    /// <exception cref="IOException">The file could not be read or stored, or the library is read-only
    /// (<see cref="LibraryReadOnlyException"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a file was denied.</exception>
    public Task<StoredMedia> StoreAsync(string sourcePath, CancellationToken cancellationToken = default) =>
        StoreAsync(sourcePath, expected: null, cancellationToken);

    /// <summary>
    /// Opens a stored file for reading. Its content is not checked against its hash.
    /// </summary>
    /// <param name="media">The file.</param>
    /// <returns>A seekable stream.</returns>
    /// <exception cref="IOException">The file is missing or cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file was denied.</exception>
    public Stream OpenRead(SoundMedia media) => OpenRead(PathOf(media), FileShare.Read | FileShare.Delete);

    /// <summary>
    /// Copies a file into the media folder. When its content is that of <paramref name="expected"/>, it
    /// goes back under exactly that name, whatever its extension is now.
    /// </summary>
    internal async Task<StoredMedia> StoreAsync(string sourcePath, SoundMedia? expected, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ThrowIfReadOnlyOrClosed();

        var extension = MediaFormats.Normalize(Path.GetExtension(sourcePath));
        if (extension is null && expected is null)
        {
            throw UnsupportedExtension();
        }

        var tempPath = Path.Combine(_directory, $"{TempPrefix}{Guid.NewGuid():N}{TempSuffix}");
        try
        {
            string hash;
            long length;

            // Not shared for writing, so a file that is still being written is refused.
            var source = OpenRead(sourcePath, FileShare.Read);
            await using (source.ConfigureAwait(false))
            {
                Directory.CreateDirectory(_directory);
                var target = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.Asynchronous);
                await using (target.ConfigureAwait(false))
                {
                    (hash, length) = await HashAsync(source, target, cancellationToken).ConfigureAwait(false);
                    // The rename must not reach the disk before the data does.
                    target.Flush(flushToDisk: true);
                }
            }

            if (hash == expected?.Sha256)
            {
                extension = expected.Extension;
            }

            var media = new SoundMedia
            {
                Sha256 = hash,
                Extension = extension ?? throw UnsupportedExtension(),
                ByteLength = length,
                OriginalFileName = LibraryNames.ForFile(Path.GetFileName(sourcePath)),
            };
            return await CommitAsync(tempPath, media, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDelete(tempPath);
        }

        static NotSupportedException UnsupportedExtension() => new("SoundNation does not import files with this extension.");
    }

    /// <summary>
    /// Gets the SHA-256 of a file.
    /// </summary>
    internal static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        var stream = OpenRead(path, FileShare.Read);
        await using (stream.ConfigureAwait(false))
        {
            return (await HashAsync(stream, copyTo: null, cancellationToken).ConfigureAwait(false)).Hash;
        }
    }

    /// <summary>
    /// Looks at a file's presence and length, not its content.
    /// </summary>
    internal MediaState Check(SoundMedia media)
    {
        // Exists does not throw: on a drive that is gone, the file does not exist.
        var file = new FileInfo(PathOf(media));
        if (!file.Exists)
        {
            return MediaState.Missing;
        }

        return file.Length == media.ByteLength ? MediaState.Available : MediaState.Damaged;
    }

    /// <summary>
    /// Deletes the files nothing refers to, and what interrupted imports left. Called only while the
    /// library is being opened, when no import can be running.
    /// </summary>
    /// <param name="isReferenced">Tells whether something uses a file, or <see langword="null"/> to keep every stored file.</param>
    /// <returns>How many stored files were deleted.</returns>
    internal int Sweep(Func<SoundMedia, bool>? isReferenced)
    {
        var deleted = 0;
        foreach (var path in ListFiles())
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith(TempPrefix, StringComparison.Ordinal) && name.EndsWith(TempSuffix, StringComparison.Ordinal))
            {
                TryDelete(path);
                continue;
            }

            // Only names this program gives are touched, never a file someone else put here.
            var media = new SoundMedia { Sha256 = Path.GetFileNameWithoutExtension(name), Extension = Path.GetExtension(name) };
            if (isReferenced is not null && media.IsValid && !isReferenced(media) && TryDelete(path))
            {
                deleted++;
            }
        }

        return deleted;
    }

    /// <summary>
    /// Stops storing and deleting files, before another copy of the program may own the folder.
    /// </summary>
    internal void Close()
    {
        lock (_heldGate)
        {
            _closed = true;
        }
    }

    internal void Keep(SoundMedia media)
    {
        lock (_heldGate)
        {
            _held[media.FileName].DeleteWhenReleased = false;
        }
    }

    internal void Release(SoundMedia media)
    {
        lock (_heldGate)
        {
            var file = _held[media.FileName];
            if (--file.Holders > 0)
            {
                return;
            }

            _held.Remove(media.FileName);
            if (file.DeleteWhenReleased && !_closed)
            {
                // Under the lock, so an import of the same content that starts now sees it gone.
                TryDelete(PathOf(media));
            }
        }
    }

    private static FileStream OpenRead(string path, FileShare share) =>
        new(path, FileMode.Open, FileAccess.Read, share, bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);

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

    private static async Task<bool> IsIntactAsync(string path, SoundMedia media, CancellationToken cancellationToken)
    {
        try
        {
            return new FileInfo(path).Length == media.ByteLength
                && await HashFileAsync(path, cancellationToken).ConfigureAwait(false) == media.Sha256;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It cannot be read, so it is no use as it is. Replacing it by the same content is harmless.
            return false;
        }
    }

    // The only place a path is made from a document, so the only place that has to refuse a bad name.
    private string PathOf(SoundMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        return media.IsValid
            ? Path.Combine(_directory, media.FileName)
            : throw new ArgumentException("The media has no valid hash and extension.", nameof(media));
    }

    private async Task<StoredMedia> CommitAsync(string tempPath, SoundMedia media, CancellationToken cancellationToken)
    {
        // Held before looking for the file, so an import that gives up cannot delete it in between.
        Hold(media);
        try
        {
            var path = PathOf(media);
            MediaStoreOutcome outcome;
            await _commitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!File.Exists(path))
                {
                    outcome = MediaStoreOutcome.New;
                }
                else
                {
                    outcome = await IsIntactAsync(path, media, cancellationToken).ConfigureAwait(false)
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
                        _held[media.FileName].DeleteWhenReleased = true;
                    }
                }
            }
            finally
            {
                _commitGate.Release();
            }

            if (_stored(media))
            {
                // A sound was missing exactly this file.
                Keep(media);
            }

            return new StoredMedia(this, media, outcome);
        }
        catch
        {
            Release(media);
            throw;
        }
    }

    private void ThrowIfReadOnlyOrClosed()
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

    private void Hold(SoundMedia media)
    {
        lock (_heldGate)
        {
            if (!_held.TryGetValue(media.FileName, out var file))
            {
                _held.Add(media.FileName, file = new HeldFile());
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
            _log($"The media folder could not be listed: {exception.GetType().Name}.");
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
            _log($"Media file {Path.GetFileName(path)} could not be deleted: {exception.GetType().Name}.");
            return false;
        }
    }

    private sealed class HeldFile
    {
        public int Holders { get; set; }

        public bool DeleteWhenReleased { get; set; }
    }
}
