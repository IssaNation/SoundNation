namespace SoundNation.Core.Library;

/// <summary>
/// A file that was just stored in the media folder. Keep it until the sound has been added, then
/// dispose it: a file that was new and that no sound took is deleted again.
/// </summary>
public sealed class StoredMedia : IDisposable
{
    private readonly MediaStore _store;
    private int _disposed;

    internal StoredMedia(MediaStore store, SoundMedia media, MediaStoreOutcome outcome)
    {
        _store = store;
        Media = media;
        Outcome = outcome;
    }

    /// <summary>Gets the description of the stored file, for the sound that uses it.</summary>
    public SoundMedia Media { get; }

    /// <summary>Gets what storing the file did.</summary>
    public MediaStoreOutcome Outcome { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _store.Release(Media);
        }
    }

    /// <summary>
    /// Marks the file as used by a sound, so it is not deleted.
    /// </summary>
    internal void Keep()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _store.Keep(Media);
    }
}
