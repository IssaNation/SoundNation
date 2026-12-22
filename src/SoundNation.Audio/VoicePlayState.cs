namespace SoundNation.Audio;

/// <summary>
/// What a sound in the list of playing sounds is doing.
/// </summary>
public enum VoicePlayState
{
    /// <summary>Playing.</summary>
    Playing,

    /// <summary>Paused; it keeps its position and its place among the 32 sounds.</summary>
    Paused,

    /// <summary>Fading out.</summary>
    Ending,
}
