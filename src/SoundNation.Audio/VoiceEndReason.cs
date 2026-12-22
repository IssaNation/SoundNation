namespace SoundNation.Audio;

/// <summary>
/// Why a sound ended.
/// </summary>
public enum VoiceEndReason
{
    /// <summary>It played to its end on at least one output.</summary>
    Finished,

    /// <summary>It was stopped with <see cref="IAudioEngine.StopSound"/> or <see cref="IAudioEngine.StopAllSounds"/>.</summary>
    Stopped,

    /// <summary>It was the oldest of 32 sounds when another one started.</summary>
    Replaced,

    /// <summary>Every output it was playing on closed, for example because the headset was unplugged.</summary>
    OutputLost,

    /// <summary>The engine stopped.</summary>
    EngineStopped,
}
