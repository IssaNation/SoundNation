namespace SoundNation.Audio.Import;

/// <summary>
/// Why a file could not be decoded.
/// </summary>
public enum SoundDecodeFailure
{
    /// <summary>The file is not a sound file.</summary>
    NotAudio,

    /// <summary>The file holds sound in a format, or a variant of one, that SoundNation does not read.</summary>
    UnsupportedFormat,

    /// <summary>The format needs a Windows decoder that this PC does not have.</summary>
    DecoderUnavailable,

    /// <summary>The file is broken.</summary>
    Damaged,

    /// <summary>The file is intact but holds no sound.</summary>
    NoAudio,

    /// <summary>The sound is longer than <see cref="SoundDecodeOptions.MaxDuration"/>.</summary>
    TooLong,
}
