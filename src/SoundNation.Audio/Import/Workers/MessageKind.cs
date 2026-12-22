namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// The messages of <see cref="WorkerProtocol"/>.
/// </summary>
internal enum MessageKind : byte
{
    /// <summary>From the process, first of all: it is ready. With the version of the protocol.</summary>
    Hello = 1,

    /// <summary>To the process: a file's handle, and the longest sound to accept.</summary>
    DecodeSound,

    /// <summary>To the process: a picture's file.</summary>
    DrawPicture,

    /// <summary>A block of the sound, 48 kHz stereo.</summary>
    Samples,

    /// <summary>The sound is complete. With its format, sample rate, channels and warnings.</summary>
    SoundEnd,

    /// <summary>The file cannot be decoded. With a <see cref="DecodeProblem"/>, a format, a number and a detail.</summary>
    Refused,

    /// <summary>The file could not be read. With the error code.</summary>
    FileError,

    /// <summary>It took more memory than the process may use, or than there is.</summary>
    NoMemory,

    /// <summary>The picture, drawn small: its width, its height and its pixels.</summary>
    Picture,

    /// <summary>The picture cannot be drawn. With a code that the app chose.</summary>
    PictureRefused,
}
