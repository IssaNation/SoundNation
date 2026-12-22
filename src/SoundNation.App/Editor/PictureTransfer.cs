using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace SoundNation.App.Editor;

/// <summary>
/// Finds the picture in what was pasted or dropped: a file, the bytes of a PNG, or a picture without a file.
/// </summary>
internal static class PictureTransfer
{
    // Windows programs put this beside the plain bitmap. It keeps what is see-through, and it goes through
    // the checks of the picture maker.
    private static readonly DataFormat<byte[]> Png = DataFormat.CreateBytesPlatformFormat("PNG");

    /// <summary>
    /// Finds the picture on the clipboard.
    /// </summary>
    /// <returns>What opens it, or <see langword="null"/> if there is none.</returns>
    public static async Task<Func<Task<Stream>>?> FindAsync(IAsyncDataTransfer data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (await data.TryGetFilesAsync() is { Length: > 0 } files)
        {
            return OpenFirst(files);
        }

        return await data.TryGetValueAsync(Png) is { Length: > 0 } png ? Open(png)
            : await data.TryGetBitmapAsync() is { } bitmap ? Open(bitmap)
            : null;
    }

    /// <summary>
    /// Finds the picture in a drop. The data is gone when the drop's event ends, so it is taken out here.
    /// </summary>
    /// <returns>What opens it, or <see langword="null"/> if there is none.</returns>
    public static Func<Task<Stream>>? Find(IDataTransfer data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.TryGetFiles() is { Length: > 0 } files)
        {
            return OpenFirst(files);
        }

        return data.TryGetValue(Png) is { Length: > 0 } png ? Open(png)
            : data.TryGetBitmap() is { } bitmap ? Open(bitmap)
            : null;
    }

    private static Func<Task<Stream>>? OpenFirst(IStorageItem[] items) =>
        items.OfType<IStorageFile>().FirstOrDefault() is { } file ? file.OpenReadAsync : null;

    private static Func<Task<Stream>> Open(byte[] content) => () => Task.FromResult<Stream>(new MemoryStream(content, writable: false));

    // Already decoded, so it only has to become small enough to go the way of every other picture.
    private static Func<Task<Stream>> Open(Bitmap bitmap) => () =>
    {
        using (bitmap)
        {
            var size = bitmap.PixelSize;
            var scale = Math.Min(1, 2.0 * PictureDrawing.MaxPixels / Math.Max(size.Width, size.Height));
            using var small = bitmap.CreateScaledBitmap(
                new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale))),
                BitmapInterpolationMode.MediumQuality);
            var stream = new MemoryStream();
            small.Save(stream, new PngBitmapEncoderOptions());
            stream.Position = 0;
            return Task.FromResult<Stream>(stream);
        }
    };
}
