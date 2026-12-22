namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// A small picture as it comes from the process that draws: only pixels, which nothing has to decode.
/// </summary>
/// <param name="Width">The width in pixels, 1 to <see cref="MaxSide"/>.</param>
/// <param name="Height">The height in pixels, 1 to <see cref="MaxSide"/>.</param>
/// <param name="Pixels">The rows from the top, without gaps. Each pixel has a byte for blue, green, red and alpha, with the
/// colours multiplied by alpha, in the sRGB colour space.</param>
public sealed record DrawnPicture(int Width, int Height, byte[] Pixels)
{
    /// <summary>The largest width and height.</summary>
    public const int MaxSide = 256;

    /// <summary>The bytes of a pixel.</summary>
    public const int PixelBytes = 4;
}
