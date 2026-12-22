namespace SoundNation.Core.Storage;

/// <summary>
/// What differs between the documents a <see cref="JsonDocumentStore{T}"/> can hold.
/// </summary>
internal sealed record JsonDocumentPolicy<T>
    where T : class
{
    /// <summary>Gets what creates the document used when nothing has been saved yet.</summary>
    public required Func<T> CreateDefault { get; init; }

    /// <summary>Gets what creates the document used when the stored one could not be read.</summary>
    public required Func<T> CreateReset { get; init; }

    /// <summary>
    /// Gets what brings a document that was read up to date. It is given <see langword="null"/> for a
    /// file that holds only <c>null</c>, and throws <see cref="System.Text.Json.JsonException"/> for a
    /// document that must count as unreadable.
    /// </summary>
    public required Func<T?, T> Upgrade { get; init; }

    /// <summary>
    /// Gets a value indicating whether each save keeps the file it replaces as <c>.bak</c>, and a load
    /// falls back to that copy.
    /// </summary>
    public bool KeepPreviousCopy { get; init; }

    /// <summary>Gets a value indicating whether the files must not be changed at all, not even to recover them.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>Gets what tells whether this build may save over a document it read. Always, if not given.</summary>
    public Func<T, bool>? CanSave { get; init; }

    /// <summary>
    /// Gets what tells, for a file that could not be read as <typeparamref name="T"/>, whether that is
    /// because a newer build wrote it. Such a file is not broken and must be left alone.
    /// </summary>
    public Func<Stream, bool>? IsFromNewerBuild { get; init; }

    /// <summary>Gets the size above which a file is not read, and so not written either.</summary>
    public long MaxFileBytes { get; init; } = long.MaxValue;
}
