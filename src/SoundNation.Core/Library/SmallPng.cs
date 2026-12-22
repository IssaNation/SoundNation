using System.Buffers.Binary;

namespace SoundNation.Core.Library;

/// <summary>
/// Checks a picture that came from elsewhere before anything decodes it.
/// </summary>
public static class SmallPng
{
    private const int MaxPixels = 256;

    // The signature, then the header chunk, which is always first and 13 bytes long.
    private static ReadOnlySpan<byte> Start => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];

    /// <summary>
    /// Gets whether this starts like a PNG file of at most 256 x 256 pixels, which is all the app stores.
    /// </summary>
    /// <param name="file">The content of the file.</param>
    /// <returns>Whether it does.</returns>
    public static bool IsAllowed(ReadOnlySpan<byte> file) =>
        file.Length > Start.Length + 8
        && file.StartsWith(Start)
        && BinaryPrimitives.ReadUInt32BigEndian(file[Start.Length..]) is > 0 and <= MaxPixels
        && BinaryPrimitives.ReadUInt32BigEndian(file[(Start.Length + 4)..]) is > 0 and <= MaxPixels;
}
