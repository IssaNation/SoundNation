using SkiaSharp;

namespace SoundNation.App.Editor;

/// <summary>
/// Turns any picture the user picks into a small PNG file for the library.
/// </summary>
/// <remarks>
/// <para>The file can come from anywhere, so its size, and the width and height in its header, are checked
/// before anything is decoded. All work is done on the thread pool, one picture at a time, because a large
/// one takes a few hundred megabytes while it is decoded.</para>
/// <para>The PNG has only the pixels: nothing else that was in the file, such as where a photo was taken.</para>
/// </remarks>
internal static class PictureMaker
{
    /// <summary>The largest file that is read.</summary>
    public const int MaxFileBytes = 20 * 1024 * 1024;

    /// <summary>The largest width and height that is decoded.</summary>
    public const int MaxSourcePixels = 8192;

    /// <summary>The largest width and height of the result.</summary>
    public const int MaxPixels = 256;

    private const string Damaged = "This picture is damaged and cannot be read.";

    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>
    /// Makes the PNG file.
    /// </summary>
    /// <param name="open">Opens the picture's file. Called on the thread pool.</param>
    /// <param name="cancellationToken">Stops waiting at once, also for a file that does not answer.</param>
    /// <returns>The content of a PNG file of at most <see cref="MaxPixels"/> a side, in the picture's proportions.
    /// A smaller picture keeps its size, and an animated one gives its first frame.</returns>
    /// <exception cref="PictureException">The picture cannot be used.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public static Task<byte[]> MakeAsync(Func<Task<Stream>> open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        return Task.Run(() => MakeCoreAsync(open, cancellationToken), cancellationToken).WaitAsync(cancellationToken);
    }

    private static async Task<byte[]> MakeCoreAsync(Func<Task<Stream>> open, CancellationToken cancellationToken)
    {
        var file = await ReadAsync(open, cancellationToken).ConfigureAwait(false);
        await OneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Convert(file);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private static async Task<byte[]> ReadAsync(Func<Task<Stream>> open, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await open().ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                // Counted while reading: a length that is asked for can be wrong or change.
                using var content = new MemoryStream();
                var buffer = new byte[128 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (content.Length + read > MaxFileBytes)
                    {
                        throw new PictureException("This picture is larger than 20 MB. Choose a smaller one.");
                    }

                    content.Write(buffer, 0, read);
                }

                return content.ToArray();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new PictureException("This file could not be read.", exception);
        }
    }

    private static byte[] Convert(byte[] file)
    {
        // This reads the header only. The codec owns the stream.
        using var codec = SKCodec.Create(new SKMemoryStream(file), out var outcome);
        if (codec is null)
        {
            throw new PictureException(outcome == SKCodecResult.Unimplemented || file.Length == 0
                ? "This file is not a picture that SoundNation can read. Choose a PNG, JPEG, GIF, WebP or BMP file."
                : Damaged);
        }

        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width <= 0 || height <= 0)
        {
            throw new PictureException(Damaged);
        }

        if (width > MaxSourcePixels || height > MaxSourcePixels)
        {
            throw new PictureException("This picture is more than 8192 pixels wide or high. Choose a smaller one.");
        }

        // Some formats can be decoded smaller right away. Twice the size that is needed keeps it sharp.
        var decoded = codec.GetScaledDimensions(Math.Min(1f, 2f * MaxPixels / Math.Max(width, height)));
        using var colors = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul, colors);
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(info))
        {
            throw new PictureException("There is not enough memory to read this picture.");
        }

        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            throw new PictureException(Damaged);
        }

        return Encode(bitmap, codec.EncodedOrigin);
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        // Phones store photos as the sensor saw them, with a note of how to turn them.
        var isOnItsSide = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var scale = Math.Min(1f, (float)MaxPixels / Math.Max(bitmap.Width, bitmap.Height));
        var width = Math.Max(1, (int)MathF.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)MathF.Round(bitmap.Height * scale));
        var target = isOnItsSide ? new SKSizeI(height, width) : new SKSizeI(width, height);

        using var surface = SKSurface.Create(new SKImageInfo(target.Width, target.Height, SKColorType.Bgra8888, SKAlphaType.Premul, bitmap.ColorSpace))
            ?? throw new PictureException("There is not enough memory to read this picture.");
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
