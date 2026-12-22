namespace SoundNation.Audio.Library;

/// <summary>
/// What loading a sound into memory did.
/// </summary>
public enum SoundLoadOutcome
{
    /// <summary>The sound can be played.</summary>
    Loaded,

    /// <summary>The library has no such sound.</summary>
    UnknownSound,

    /// <summary>The sound's file is gone or cannot be reached.</summary>
    Missing,

    /// <summary>The file is not what was imported, or its sound is broken.</summary>
    Damaged,

    /// <summary>This PC cannot decode the file.</summary>
    Unsupported,

    /// <summary>The sound is longer than SoundNation takes.</summary>
    TooLong,

    /// <summary>The memory budget is used up. Only loading ahead ends like this, never a sound that is played.</summary>
    NoRoom,

    /// <summary>The file could not be read, for a reason that may pass.</summary>
    FileError,

    /// <summary>Decoding took too long and was given up, or is not possible any more because too many files did.</summary>
    TimedOut,

    /// <summary>The sound was removed or the cache was closed before it was loaded.</summary>
    Cancelled,
}
