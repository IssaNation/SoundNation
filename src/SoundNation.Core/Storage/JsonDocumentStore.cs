using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SoundNation.Core.Storage;

/// <summary>
/// Stores one document as a JSON file. Saves write a temporary file next to the target and then put it
/// in the target's place by renaming, so a crash never leaves half a file.
/// </summary>
/// <remarks>
/// <para>A file that cannot be read is moved aside under a name with the time, never replacing an
/// earlier copy.</para>
/// <para>With <see cref="JsonDocumentPolicy{T}.KeepPreviousCopy"/>, a save is two renames: the file to
/// <c>.bak</c>, then the new file into its place. A crash between them leaves only <c>.bak</c>, which
/// the next load uses.</para>
/// <para>A disk can hang, so nothing of this is done on the thread of the caller, which may be that of the window.</para>
/// </remarks>
internal sealed class JsonDocumentStore<T> : IDisposable
    where T : class
{
    /// <summary>What follows the file's name in the name of the copy of the save before.</summary>
    public const string PreviousCopySuffix = ".bak";

    /// <summary>What follows the file's name, before the time, in the name of a copy kept because it could not be read.</summary>
    public const string UnreadableSuffix = ".unreadable";

    private const string TempSuffix = ".tmp";

    private readonly string _previousCopyPath;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly JsonDocumentPolicy<T> _policy;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string? _unreadableCopyPath;
    private volatile bool _isReadOnly;

    // Whether what was saved before is gone, and nothing has been restored since; and the hash of what this store has written since, which only
    // stands in for it, such as the defaults of a reset. Any other file is one that somebody put there. Only under the gate.
    private bool _isLost;
    private byte[]? _standIn;

    public JsonDocumentStore(string filePath, JsonTypeInfo<T> typeInfo, JsonDocumentPolicy<T> policy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
        _previousCopyPath = FilePath + PreviousCopySuffix;
        _typeInfo = typeInfo;
        _policy = policy;
        _isReadOnly = policy.ReadOnly;
    }

    /// <summary>
    /// Raised each time a load or update kept an unreadable file aside, with the full path of the copy.
    /// It is raised after the store's lock is released and before the call returns.
    /// </summary>
    public event EventHandler<string>? KeptUnreadable;

    private enum ReadStatus
    {
        Read,
        Missing,
        Unreadable,
        TooLarge,
        NewerVersion,
    }

    public string FilePath { get; }

    /// <summary>Gets where the last unreadable file was kept, or <see langword="null"/> if there was none.</summary>
    public string? UnreadableCopyPath => _unreadableCopyPath;

    /// <summary>
    /// Gets a value indicating whether saves are refused: the store was opened that way, or the last
    /// load found a file this build must not replace.
    /// </summary>
    public bool IsReadOnly => _isReadOnly;

    public async Task<DocumentLoad<T>> LoadAsync(CancellationToken cancellationToken = default)
    {
        string? keptAs = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            var load = await LoadUnderGateAsync(cancellationToken).ConfigureAwait(false);
            keptAs = load.KeptAs;
            return load;
        }
        finally
        {
            _gate.Release();
            ReportKept(keptAs);
        }
    }

    /// <summary>
    /// Reads the copy of the save before.
    /// </summary>
    /// <returns>Whether the copy is readable or absent, and the document if there is one.</returns>
    public async Task<(bool IsReadableOrAbsent, T? Document)> ReadPreviousCopyAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            var (status, document, _) = await ReadAsync(_previousCopyPath, cancellationToken).ConfigureAwait(false);
            return (status is ReadStatus.Read or ReadStatus.Missing, document);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(T document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            await SaveUnderGateAsync(document, cancellationToken).ConfigureAwait(false);
            _isLost = false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Loads the document, applies the change and saves the result under one lock.
    /// </summary>
    /// <param name="change">Returns the new document from the stored one.</param>
    /// <param name="restore">Used in place of <paramref name="change"/> if what was saved before is gone: there was no file, or it could not be
    /// read, now or before, and the file has only what this store has written since.</param>
    /// <param name="cancellationToken">Cancels the change; the previous document is then kept.</param>
    public async Task<T> UpdateAsync(Func<T, T> change, Func<T, T>? restore = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        string? keptAs = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            var load = await LoadUnderGateAsync(cancellationToken).ConfigureAwait(false);
            keptAs = load.KeptAs;
            var isRestoring = _isLost && restore is not null;
            var updated = isRestoring ? restore!(load.Document) : change(load.Document);
            await SaveUnderGateAsync(updated, cancellationToken).ConfigureAwait(false);
            _isLost &= !isRestoring;
            return updated;
        }
        finally
        {
            // Reported even when the change or its save failed: the file was kept aside before either.
            _gate.Release();
            ReportKept(keptAs);
        }
    }

    /// <summary>
    /// Deletes the temporary files of saves that were killed before they finished. Call it only when no
    /// other process can be saving the document.
    /// </summary>
    public void DeleteAbandonedTempFiles()
    {
        try
        {
            // The dot belongs to every temporary name, so the document itself never matches.
            foreach (var path in Directory.GetFiles(Path.GetDirectoryName(FilePath)!, $"{Path.GetFileName(FilePath)}.*{TempSuffix}"))
            {
                // Only the names a save gives, never a file someone else put here.
                var id = path.AsSpan(FilePath.Length + 1, Math.Max(0, path.Length - FilePath.Length - 1 - TempSuffix.Length));
                if (Guid.TryParseExact(id, "N", out _))
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Harmless: the next open tries again.
        }
    }

    /// <summary>
    /// Keeps a copy of the document as it is on disk, under the name an unreadable one would get. Call it
    /// after a load that lost something, before the next save.
    /// </summary>
    /// <returns>The full path of the copy.</returns>
    public string KeepCopyAside() => KeepAside(File.Exists(FilePath) ? FilePath : _previousCopyPath, File.Copy);

    public void Dispose() => _gate.Dispose();

    private void ReportKept(string? keptAs)
    {
        if (keptAs is not null)
        {
            KeptUnreadable?.Invoke(this, keptAs);
        }
    }

    private async Task<DocumentLoad<T>> LoadUnderGateAsync(CancellationToken cancellationToken)
    {
        var (status, document, hash) = await ReadAsync(FilePath, cancellationToken).ConfigureAwait(false);
        if (status == ReadStatus.Read)
        {
            _isReadOnly = _policy.ReadOnly || !CanSave(document!);
            _isLost = _isLost && _standIn is not null && _standIn.AsSpan().SequenceEqual(hash);
            return new(document!, DocumentLoadOutcome.Loaded);
        }

        if (LeaveAlone(status) is { } untouched)
        {
            return untouched;
        }

        // Both files are read before either is moved, so a previous copy that must be left alone is.
        var (previousStatus, previous, _) = _policy.KeepPreviousCopy
            ? await ReadAsync(_previousCopyPath, cancellationToken).ConfigureAwait(false)
            : (ReadStatus.Missing, null, null);
        if (LeaveAlone(previousStatus) is { } untouchedPrevious)
        {
            return untouchedPrevious;
        }

        if (status == ReadStatus.Missing && previousStatus == ReadStatus.Missing)
        {
            // The defaults, unless this store reset an unreadable document and could not save the
            // reset: the reset document then stays in use for the rest of the run.
            _isLost = true;
            return new(_unreadableCopyPath is null ? _policy.CreateDefault() : _policy.CreateReset(), DocumentLoadOutcome.NothingSaved);
        }

        _isReadOnly = _policy.ReadOnly || (previous is not null && !CanSave(previous));
        string? keptAs = null;
        if (!_isReadOnly)
        {
            // The previous copy goes first. It would otherwise be overwritten by a later save, and if
            // moving the main file then fails, the next load finds the same situation again.
            keptAs = previousStatus == ReadStatus.Unreadable ? KeepAside(_previousCopyPath, File.Move) : null;
            keptAs = status == ReadStatus.Unreadable ? KeepAside(FilePath, File.Move) : keptAs;
            _unreadableCopyPath = keptAs ?? _unreadableCopyPath;
        }

        var recovered = previous ?? _policy.CreateReset();
        var outcome = previous is null ? DocumentLoadOutcome.Reset : DocumentLoadOutcome.RecoveredFromPreviousCopy;
        _isLost |= previous is null;
        return new(recovered, outcome, keptAs, NeedsSave: !_isReadOnly && !await TryWriteBackAsync(recovered).ConfigureAwait(false));
    }

    private DocumentLoad<T>? LeaveAlone(ReadStatus status)
    {
        if (status is not (ReadStatus.TooLarge or ReadStatus.NewerVersion))
        {
            return null;
        }

        _isReadOnly = true;
        return new(
            _policy.CreateDefault(),
            status == ReadStatus.TooLarge ? DocumentLoadOutcome.TooLarge : DocumentLoadOutcome.NewerVersion);
    }

    private bool CanSave(T document) => _policy.CanSave?.Invoke(document) ?? true;

    // Saved at once, and not cancelled once a file has moved, so the next start finds this document
    // even if nothing else is saved before then. If it fails, this run still uses the document.
    private async Task<bool> TryWriteBackAsync(T document)
    {
        try
        {
            await SaveUnderGateAsync(document, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string KeepAside(string path, Action<string, string, bool> moveOrCopy)
    {
        var keptAt = DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var baseName = $"{path}{UnreadableSuffix}-{keptAt}";
        for (var attempt = 1; ; attempt++)
        {
            // Two documents kept in the same second get -2, -3 and so on.
            var copyPath = attempt == 1 ? baseName : $"{baseName}-{attempt}";
            if (File.Exists(copyPath))
            {
                continue;
            }

            try
            {
                moveOrCopy(path, copyPath, false);
                return copyPath;
            }
            catch (IOException) when (File.Exists(copyPath))
            {
                // Another process took the name in between; try the next one.
            }
        }
    }

    private async Task SaveUnderGateAsync(T document, CancellationToken cancellationToken)
    {
        if (_isReadOnly)
        {
            throw new IOException("The document was opened read-only and cannot be saved.");
        }

        var tempPath = $"{FilePath}.{Guid.NewGuid():N}{TempSuffix}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            byte[]? standIn = null;
            var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, bufferSize: 4096, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, document, _typeInfo, cancellationToken).ConfigureAwait(false);

                // The next start could not read it, so the file that is there is worth more.
                if (stream.Length > _policy.MaxFileBytes)
                {
                    throw new IOException("The document is too large to be read again.");
                }

                // The renames below must not reach the disk before the data does.
                stream.Flush(flushToDisk: true);
                standIn = await HashIfLostAsync(stream, cancellationToken).ConfigureAwait(false);
            }

            await FileRetry.RunAsync(() => PutInPlace(tempPath)).ConfigureAwait(false);
            _standIn = standIn;
        }
        finally
        {
            // Only left behind when the write or the rename failed.
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private void PutInPlace(string tempPath)
    {
        // On a retry after only the second rename failed, the file is already the previous copy.
        if (_policy.KeepPreviousCopy && File.Exists(FilePath))
        {
            File.Move(FilePath, _previousCopyPath, overwrite: true);
        }

        File.Move(tempPath, FilePath, overwrite: true);
    }

    // From the stream that is open, because another program may take the file as soon as it is closed.
    private async Task<byte[]?> HashIfLostAsync(FileStream stream, CancellationToken cancellationToken)
    {
        if (!_isLost)
        {
            return null;
        }

        stream.Position = 0;
        return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(ReadStatus Status, T? Document, byte[]? Hash)> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            // Sharing Delete lets another process's save rename the file while it is read here.
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 4096, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                if (stream.Length > _policy.MaxFileBytes)
                {
                    return (ReadStatus.TooLarge, null, null);
                }

                try
                {
                    var read = await JsonSerializer.DeserializeAsync(stream, _typeInfo, cancellationToken).ConfigureAwait(false);
                    return (ReadStatus.Read, _policy.Upgrade(read), await HashIfLostAsync(stream, cancellationToken).ConfigureAwait(false));
                }
                catch (JsonException)
                {
                    stream.Position = 0;
                    return (_policy.IsFromNewerBuild?.Invoke(stream) == true ? ReadStatus.NewerVersion : ReadStatus.Unreadable, null, null);
                }
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return (ReadStatus.Missing, null, null);
        }
    }
}
