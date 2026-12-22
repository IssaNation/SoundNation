namespace SoundNation.App.Soundboard;

/// <summary>
/// What a sound's tile shows beside its look and name.
/// </summary>
internal enum TileState
{
    /// <summary>Nothing: a click plays the sound.</summary>
    Ready,

    /// <summary>The sound was asked for and is being loaded.</summary>
    Loading,

    /// <summary>The sound plays.</summary>
    Playing,

    /// <summary>The user listens to the sound alone, to try it out. A click ends that.</summary>
    Listening,

    /// <summary>The sound is paused.</summary>
    Paused,

    /// <summary>The sound's file is gone.</summary>
    Missing,

    /// <summary>The sound's file is broken.</summary>
    Damaged,

    /// <summary>This PC cannot decode the sound's file.</summary>
    Unsupported,
}
