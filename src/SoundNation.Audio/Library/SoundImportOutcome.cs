namespace SoundNation.Audio.Library;

/// <summary>
/// What importing one file did.
/// </summary>
public enum SoundImportOutcome
{
    /// <summary>The file is a new sound in the library.</summary>
    Added,

    /// <summary>The library has a sound with the same content. No second one was made.</summary>
    AlreadyInLibrary,

    /// <summary>There is no such file or folder.</summary>
    Missing,

    /// <summary>The file is no sound, or one this PC cannot decode.</summary>
    Unsupported,

    /// <summary>The file is broken or holds no sound.</summary>
    Damaged,

    /// <summary>The sound is too long to keep in memory.</summary>
    TooLong,

    /// <summary>The file is too large.</summary>
    TooLarge,

    /// <summary>The file could not be read, or there was no room for the copy.</summary>
    FileError,

    /// <summary>Decoding took too long and was given up.</summary>
    TimedOut,

    /// <summary>The import was cancelled before this file was done.</summary>
    Cancelled,
}
