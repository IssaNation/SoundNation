namespace SoundNation.Core.Library;

/// <summary>
/// The file extensions a sound file may have. The list keeps other files out of an import and other
/// names out of the media folder; what a file really holds is decided by its content, when it is decoded.
/// </summary>
public static class MediaFormats
{
    // Beyond the advertised WAV, MP3, OGG, Opus, FLAC, M4A and AAC, these are other names for the same
    // formats and formats Windows can often decode. An older build drops media with an extension it does
    // not know, so adding one means raising the library's minimumWriterVersion (docs/library-format.md).
    private static readonly string[] Known =
        [".wav", ".mp3", ".ogg", ".oga", ".opus", ".flac", ".m4a", ".aac", ".mp4", ".wma", ".webm"];

    /// <summary>
    /// Tells whether a file with this extension can be imported.
    /// </summary>
    /// <param name="extension">The extension with its dot, in any case.</param>
    /// <returns>Whether it can.</returns>
    public static bool IsSupported(string? extension) => Normalize(extension) is not null;

    /// <summary>Gets the extension in lower case, or <see langword="null"/> if it is not supported.</summary>
    internal static string? Normalize(string? extension) =>
        Array.Find(Known, known => string.Equals(known, extension, StringComparison.OrdinalIgnoreCase));
}
