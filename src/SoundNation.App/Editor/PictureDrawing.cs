using SkiaSharp;

namespace SoundNation.App.Editor;

/// <summary>
/// Draws a picture small and upright, as a PNG file. It runs in a process of its own, because the picture can come from
/// anywhere.
/// </summary>
/// <remarks>The width and height in the picture's header are checked before anything is decoded.</remarks>
internal static class PictureDrawing
{
    /// <summary>The largest width and height that is decoded.</summary>
    public const int MaxSourcePixels = 8192;

    /// <summary>The largest width and height of the result.</summary>
    public const int MaxPixels = 256;

    /// <summary>
    /// Makes the PNG file.
    /// </summary>
    /// <param name="file">The picture's file.</param>
    /// <returns>The PNG file, or the problem.</returns>
    public static (PictureProblem Problem, byte[]? Png) Draw(byte[] file)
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
        var info = new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul, colors);
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(info))
        {
            return (PictureProblem.NoMemory, null);
        }

        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            return (PictureProblem.Damaged, null);
        }

        return Encode(bitmap, codec.EncodedOrigin) is { } png ? (PictureProblem.None, png) : (PictureProblem.NoMemory, null);
    }

    private static byte[]? Encode(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        // Phones store photos as the sensor saw them, with a note of how to turn them.
        var isOnItsSide = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var scale = Math.Min(1f, (float)MaxPixels / Math.Max(bitmap.Width, bitmap.Height));
        var width = Math.Max(1, (int)MathF.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)MathF.Round(bitmap.Height * scale));
        var target = isOnItsSide ? new SKSizeI(height, width) : new SKSizeI(width, height);

        using var surface = SKSurface.Create(new SKImageInfo(target.Width, target.Height, SKColorType.Bgra8888, SKAlphaType.Premul, bitmap.ColorSpace));
        if (surface is null)
        {
            return null;
        }

        surface.Canvas.SetMatrix(Turn(origin, target.Width, target.Height));

        // Shares the pixels, which stay until this method ends.
        using var pixels = bitmap.PeekPixels();
        using var image = SKImage.FromPixels(pixels);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var result = surface.Snapshot();
        using var png = result.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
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
