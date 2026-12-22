namespace SoundNation.Audio.Import;

/// <summary>
/// Which decoder reads a file.
/// </summary>
public enum SoundDecoderKind
{
    /// <summary>None: the file is not a sound SoundNation can read.</summary>
    None,

    /// <summary>SoundNation's own WAV reader.</summary>
    Wave,

    /// <summary>SoundNation's own Ogg reader with the Concentus Opus decoder.</summary>
    Opus,

    /// <summary>The NVorbis decoder.</summary>
    Vorbis,

    /// <summary>Windows' own decoders, through Media Foundation.</summary>
    MediaFoundation,
}
