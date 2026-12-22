using Avalonia.Media.Imaging;
using SoundNation.Core.Library;

namespace SoundNation.App.Services;

/// <summary>
/// The decoded pictures of sounds. It keeps the ones used last, within a fixed amount of memory.
/// </summary>
/// <remarks>On the UI thread only; reading and decoding happen in the background.</remarks>
internal sealed class SoundPictures
{
    /// <summary>
    /// How many pictures are kept. At 256 x 256 pixels each takes 256 KB, so all together 32 MB.
    /// </summary>
    internal const int Capacity = 128;

    private const int MaxPixels = 256;

    private readonly SoundSession _session;

    // The one used last is at the end.
    private readonly LinkedList<(string Hash, Task<Bitmap?> Picture)> _order = new();
    private readonly Dictionary<string, LinkedListNode<(string Hash, Task<Bitmap?> Picture)>> _pictures = new(StringComparer.Ordinal);

    public SoundPictures(SoundSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    /// <summary>Gets how many pictures are kept now.</summary>
    internal int Count => _pictures.Count;

    /// <summary>
    /// Gets a picture. The task has already completed if the picture is in memory.
    /// </summary>
    /// <param name="image">The picture.</param>
    /// <returns>The decoded picture, or <see langword="null"/> if it is missing or damaged. Do not dispose it:
    /// others may show it too.</returns>
    public Task<Bitmap?> GetAsync(SoundImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (_session.Library?.Images is not { } images)
        {
            return Task.FromResult<Bitmap?>(null);
        }

        if (_pictures.TryGetValue(image.Sha256, out var known))
        {
            _order.Remove(known);
            _order.AddLast(known);

            // One that could not be read is tried again: it may have been stored again since.
            if (known.Value.Picture is not { IsCompletedSuccessfully: true, Result: null })
            {
                return known.Value.Picture;
            }

            Forget(known);
        }

        var node = _order.AddLast((image.Sha256, Task.Run(() => DecodeAsync(images, image))));
        _pictures.Add(image.Sha256, node);
        if (_pictures.Count > Capacity)
        {
            // Not disposed, because it may still be on the screen. It goes with the last control that shows it.
            Forget(_order.First!);
        }

        return node.Value.Picture;
    }

    private static async Task<Bitmap?> DecodeAsync(ImageStore images, SoundImage image)
    {
        if (await images.ReadAsync(image).ConfigureAwait(false) is not { } png)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(png, writable: false);
            var picture = new Bitmap(stream);

            // The app stores small pictures only, so a large one came from elsewhere.
            if (picture.PixelSize.Width <= MaxPixels && picture.PixelSize.Height <= MaxPixels)
            {
                return picture;
            }

            picture.Dispose();
            return null;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            // It has the right hash, but it is no picture.
            return null;
        }
    }

    private void Forget(LinkedListNode<(string Hash, Task<Bitmap?> Picture)> node)
    {
        _order.Remove(node);
        _pictures.Remove(node.Value.Hash);
    }
}
