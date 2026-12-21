namespace SoundNation.Audio;

/// <summary>
/// Identifies one playing instance of a sound, so that it can be stopped on its own.
/// </summary>
/// <param name="Value">A number unique within the engine; 0 means no voice.</param>
public readonly record struct VoiceId(long Value)
{
    /// <summary>
    /// No voice: returned when a sound could not be started because the engine is not running.
    /// </summary>
    public static readonly VoiceId None;

    /// <summary>
    /// Gets a value indicating whether this identifies a voice.
    /// </summary>
    public bool IsNone => Value == 0;
}
