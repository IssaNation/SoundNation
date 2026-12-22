using System.Runtime.InteropServices;
using SkiaSharp;
using SoundNation.Audio.Import.Workers;

namespace SoundNation.App.Editor;

/// <summary>
/// Draws a picture small and upright. That runs in a process of its own, because the picture can come from anywhere. Only
/// the pixels come back, and the app itself makes the file to store.
/// </summary>
/// <remarks>The width and height in the picture's header are checked before anything is decoded.</remarks>
internal static class PictureDrawing
{
    /// <summary>The largest width and height that is decoded.</summary>
    public const int MaxSourcePixels = 8192;

    /// <summary>The largest width and height of the result.</summary>
    public const int MaxPixels = DrawnPicture.MaxSide;

    /// <summary>
    /// Draws the picture.
    /// </summary>
    /// <param name="file">The picture's file.</param>
    /// <returns>The small picture, or the problem.</returns>
    public static (PictureProblem Problem, DrawnPicture? Picture) Draw(byte[] file)
    {
        // This reads the header only. The codec owns the stream.
        using var codec = SKCodec.Create(new SKMemoryStream(file), out var outcome);
        if (codec is null)
        {
            return (outcome == SKCodecResult.Unimplemented || file.Length == 0 ? PictureProblem.NotAPicture : PictureProblem.Damaged, null);
        }

        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width <= 0 || height <= 0)
        {
            return (PictureProblem.Damaged, null);
        }

        if (width > MaxSourcePixels || height > MaxSourcePixels)
        {
            return (PictureProblem.TooManyPixels, null);
        }

        // Some formats can be decoded smaller right away. Twice the size that is needed keeps it sharp.
        var decoded = codec.GetScaledDimensions(Math.Min(1f, 2f * MaxPixels / Math.Max(width, height)));
        using var colors = SKColorSpace.CreateSrgb();
        var info = Info(decoded.Width, decoded.Height, colors);
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(info))
        {
            return (PictureProblem.NoMemory, null);
        }

        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            return (PictureProblem.Damaged, null);
        }

        return Shrink(bitmap, codec.EncodedOrigin) is { } picture ? (PictureProblem.None, picture) : (PictureProblem.NoMemory, null);
    }

    /// <summary>
    /// Makes the PNG file of a small picture.
    /// </summary>
    /// <param name="picture">The picture.</param>
    /// <returns>The file.</returns>
    public static byte[] ToPng(DrawnPicture picture)
    {
        using var colors = SKColorSpace.CreateSrgb();
        using var image = SKImage.FromPixelCopy(Info(picture.Width, picture.Height, colors), picture.Pixels);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static SKImageInfo Info(int width, int height, SKColorSpace colors) => new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, colors);

    private static DrawnPicture? Shrink(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        // Phones store photos as the sensor saw them, with a note of how to turn them.
        var isOnItsSide = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var scale = Math.Min(1f, (float)MaxPixels / Math.Max(bitmap.Width, bitmap.Height));
        var width = Math.Max(1, (int)MathF.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)MathF.Round(bitmap.Height * scale));
        var target = isOnItsSide ? new SKSizeI(height, width) : new SKSizeI(width, height);

        var info = Info(target.Width, target.Height, bitmap.ColorSpace);
        using var surface = SKSurface.Create(info);
        if (surface is null)
        {
            return null;
        }

        surface.Canvas.SetMatrix(Turn(origin, target.Width, target.Height));

        // Shares the pixels, which stay until this method ends.
        using var pixels = bitmap.PeekPixels();
        using var image = SKImage.FromPixels(pixels);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var result = new byte[info.BytesSize];
        var handle = GCHandle.Alloc(result, GCHandleType.Pinned);
        try
        {
            return surface.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes, 0, 0) ? new(target.Width, target.Height, result) : null;
        }
        finally
        {
            handle.Free();
        }
    }

    // From the stored picture to the upright one, whose size is given.
    private static SKMatrix Turn(SKEncodedOrigin origin, float width, float height) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, width, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, width, -1, 0, height, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, height, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
