namespace SoundNation.Audio.Import;

/// <summary>
/// Why a file cannot be decoded, one for each message to the user. A process that decodes sends this instead of a text:
/// see <see cref="DecodeMessages"/>.
/// </summary>
internal enum DecodeProblem : byte
{
    /// <summary>The file is broken. Also what an unknown value stands for.</summary>
    Damaged,
    NotRecognized,
    Empty,
    TagWithoutSound,
    NoSound,
    OggFlac,
    OtherOgg,
    Aiff,
    Midi,
    HeicImage,
    PngImage,
    JpegImage,
    GifImage,
    WebPImage,
    AviVideo,
    Archive,
    Pdf,
    UnsupportedByWindows,
    UnsupportedWave,

    /// <summary>With the rate in Hz.</summary>
    SampleRate,

    /// <summary>With the number of channels.</summary>
    Channels,

    /// <summary>With the number of channels.</summary>
    SurroundVorbis,
    OpusTooNew,
    OpusLayout,
    DecoderUnavailable,

    /// <summary>With the length in seconds, or 0 if it is not known.</summary>
    TooLong,
}
