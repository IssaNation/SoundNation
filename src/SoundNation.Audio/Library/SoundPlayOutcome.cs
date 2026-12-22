namespace SoundNation.Audio.Library;

/// <summary>
/// What came of asking the <see cref="LibrarySoundPlayer"/> for a sound.
/// </summary>
public enum SoundPlayOutcome
{
    /// <summary>The sound plays.</summary>
    Started,

    /// <summary>
    /// The sound is being loaded. <see cref="SoundPlayResult.Later"/> tells what comes of it.
    /// </summary>
    Loading,

    /// <summary>
    /// Loading took longer than <see cref="LibrarySoundPlayer.StartLimit"/>, so the sound was not started.
    /// It is in memory now, and plays at once the next time.
    /// </summary>
    LoadedTooLate,

    /// <summary>Before the sound was loaded, it was stopped, removed or asked for again.</summary>
    Cancelled,

    /// <summary>The sound cannot be loaded; see <see cref="SoundPlayResult.LoadOutcome"/>.</summary>
    NotLoaded,

    /// <summary>The engine did not take the sound; see <see cref="SoundPlayResult.Refusal"/>.</summary>
    Refused,
}
