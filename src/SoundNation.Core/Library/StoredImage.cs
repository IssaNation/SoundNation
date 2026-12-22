namespace SoundNation.Core.Library;

/// <summary>
/// A picture that was just stored. Keep it until a sound has it, then dispose it: a picture that was new
/// and that no sound took is deleted again.
/// </summary>
public sealed class StoredImage : IDisposable
{
    private readonly ImageStore _store;
    private int _disposed;

    internal StoredImage(ImageStore store, SoundImage image)
    {
        _store = store;
        Image = image;
    }

    /// <summary>Gets the picture, for <see cref="SoundLibrary.SetSoundLook"/>.</summary>
    public SoundImage Image { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _store.Release(Image);
        }
    }
}
