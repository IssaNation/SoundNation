namespace SoundNation.Core.Library;

/// <summary>
/// What giving a sound a file again did.
/// </summary>
public enum RelinkOutcome
{
    /// <summary>The sound has the file now.</summary>
    Relinked,

    /// <summary>
    /// The file is not the one the sound had, and nothing was changed. Ask the user, then call again
    /// accepting different content.
    /// </summary>
    DifferentContent,

    /// <summary>The library has no such sound.</summary>
    UnknownSound,
}
