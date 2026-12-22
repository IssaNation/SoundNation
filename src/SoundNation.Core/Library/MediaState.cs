namespace SoundNation.Core.Library;

/// <summary>
/// Whether a sound's file can be played. Worked out while the program runs, never stored.
/// </summary>
public enum MediaState
{
    /// <summary>The library has no such sound.</summary>
    Unknown,

    /// <summary>The file is there with the right length. Its content is checked when it is decoded.</summary>
    Available,

    /// <summary>The file is gone or cannot be reached.</summary>
    Missing,

    /// <summary>The file is there but its content is not what was imported, or it cannot be decoded.</summary>
    Damaged,

    /// <summary>This PC has no decoder for the file.</summary>
    Unsupported,
}
