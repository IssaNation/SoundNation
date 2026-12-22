namespace SoundNation.Audio.Import;

/// <summary>
/// What a file contains, judged by its contents (see <see cref="SoundFormatDetector"/>).
/// </summary>
/// <param name="Name">The format for display, for example "MP3" or "PNG image".</param>
/// <param name="Decoder">The decoder that reads it, or <see cref="SoundDecoderKind.None"/>.</param>
/// <param name="AudioOffset">Where the sound starts in the file: past a leading tag, or 0.</param>
public sealed record DetectedFormat(string Name, SoundDecoderKind Decoder, long AudioOffset = 0)
{
    // The file name extensions that fit the format; any other one gives a warning.
    internal IReadOnlyList<string> Extensions { get; init; } = [];

    // The MIME type that tells Media Foundation which parser to use, instead of letting it guess.
    internal string? MediaType { get; init; }

    // The codec Media Foundation must have for a format SoundNation advertises. Null for the extras
    // that work only when Windows happens to decode them.
    internal string? RequiredCodec { get; init; }

    // Why the file is refused, when Decoder is None.
    internal SoundDecodeFailure Refusal { get; init; }

    internal string? RefusalMessage { get; init; }
}
