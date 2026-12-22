namespace SoundNation.Core.Library;

/// <summary>
/// The library's folder of imported sound files. Each file is named by the SHA-256 of its content and
/// never changes, so the same file imported twice is stored once.
/// </summary>
/// <remarks>
/// Get it from <see cref="SoundLibrary.Media"/>. All members can be called from any thread.
/// </remarks>
public sealed class MediaStore
{
    private readonly ContentFolder _folder;
    private readonly Func<SoundMedia, bool> _stored;

    /// <param name="folder">The media folder.</param>
    /// <param name="stored">Called when a verified file is in place. Returns whether a sound uses it already.</param>
    internal MediaStore(ContentFolder folder, Func<SoundMedia, bool> stored)
    {
        _folder = folder;
        _stored = stored;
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
    public Stream OpenRead(SoundMedia media) => ContentFolder.OpenRead(PathOf(media), FileShare.Read | FileShare.Delete);

    /// <summary>
    /// Copies a file into the media folder. When its content is that of <paramref name="expected"/>, it
    /// goes back under exactly that name, whatever its extension is now.
    /// </summary>
    internal async Task<StoredMedia> StoreAsync(string sourcePath, SoundMedia? expected, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        _folder.ThrowIfReadOnlyOrClosed();

        var extension = MediaFormats.Normalize(Path.GetExtension(sourcePath));
        if (extension is null && expected is null)
        {
            throw UnsupportedExtension();
        }

        // Not shared for writing, so a file that is still being written is refused.
        var source = ContentFolder.OpenRead(sourcePath, FileShare.Read);
        await using (source.ConfigureAwait(false))
        {
            var (media, outcome) = await _folder.StoreAsync(source, Describe, _stored, cancellationToken).ConfigureAwait(false);
            return new StoredMedia(this, media, outcome);
        }

        (SoundMedia Media, string FileName) Describe(string hash, long length)
        {
            var media = new SoundMedia
            {
                Sha256 = hash,
                Extension = (hash == expected?.Sha256 ? expected.Extension : extension) ?? throw UnsupportedExtension(),
                ByteLength = length,
                OriginalFileName = LibraryNames.ForFile(Path.GetFileName(sourcePath)),
            };
            return (media, media.FileName);
        }

        static NotSupportedException UnsupportedExtension() => new("SoundNation does not import files with this extension.");
    }

    /// <summary>
    /// Copies a stream into the media folder if it holds exactly this file.
    /// </summary>
    /// <param name="source">The content.</param>
    /// <param name="expected">The file it has to be.</param>
    /// <param name="mismatch">Makes the exception for another content.</param>
    /// <param name="cancellationToken">Cancels the copy; nothing is left behind.</param>
    internal async Task<StoredMedia> StoreAsync(Stream source, SoundMedia expected, Func<Exception> mismatch, CancellationToken cancellationToken)
    {
        // Checked before the hash becomes a file name.
        PathOf(expected);
        var (media, outcome) = await _folder.StoreAsync(
            source,
            (hash, length) => hash == expected.Sha256 && length == expected.ByteLength ? (expected, expected.FileName) : throw mismatch(),
            _stored,
            cancellationToken).ConfigureAwait(false);
        return new(this, media, outcome);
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
    /// Deletes the files nothing refers to, and what interrupted imports left.
    /// </summary>
    /// <param name="usedHashes">The content that must stay, or <see langword="null"/> to keep every stored file.</param>
    /// <returns>How many stored files were deleted.</returns>
    internal int Sweep(HashSet<string>? usedHashes) => _folder.Sweep(usedHashes is null ? null : name =>
    {
        // Only names this program gives are touched.
        var media = new SoundMedia { Sha256 = Path.GetFileNameWithoutExtension(name), Extension = Path.GetExtension(name) };
        return media.IsValid && !usedHashes.Contains(media.Sha256);
    });

    internal void Keep(SoundMedia media) => _folder.TryKeep(media.FileName);

    internal void Release(SoundMedia media) => _folder.Release(media.FileName);

    // The only place a path is made from a document, so the only place that has to refuse a bad name.
    private string PathOf(SoundMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        return media.IsValid
            ? _folder.PathOf(media.FileName)
            : throw new ArgumentException("The media has no valid hash and extension.", nameof(media));
    }
}
