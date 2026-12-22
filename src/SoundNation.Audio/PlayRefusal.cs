namespace SoundNation.Audio;

/// <summary>
/// Why a sound did not start.
/// </summary>
public enum PlayRefusal
{
    /// <summary>It did start.</summary>
    None,

    /// <summary>The engine is not running.</summary>
    EngineStopped,

    /// <summary>None of the outputs the sound goes to is running.</summary>
    NoOutput,

    /// <summary>
    /// 32 sounds are playing and all 16 spare places hold sounds that are still fading out. It takes
    /// dozens of starts within a few milliseconds, or many long fades at once, to get here.
    /// </summary>
    VoiceLimit,

    /// <summary>The clip has no audio in it.</summary>
    EmptyClip,
}
