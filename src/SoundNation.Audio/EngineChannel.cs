namespace SoundNation.Audio;

/// <summary>
/// A channel inside the audio engine. Each has a level, a mute and a send to each of the
/// <see cref="AudioOutputs"/>.
/// </summary>
public enum EngineChannel
{
    /// <summary>
    /// The microphone passthrough.
    /// </summary>
    Microphone,

    /// <summary>
    /// The soundboard: every playing sound.
    /// </summary>
    Sounds,
}
