namespace SoundNation.Audio.Library;

/// <summary>
/// What <see cref="LibrarySoundPlayer.Play"/> stops when the sound starts.
/// </summary>
[Flags]
public enum SoundStops
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>What plays of the same sound.</summary>
    Itself = 1,

    /// <summary>Everything else.</summary>
    Others = 2,

    /// <summary>All that plays.</summary>
    All = Itself | Others,
}
