namespace SoundNation.Audio;

/// <summary>
/// What feeds the voice bus, the voice that others hear through <see cref="EngineChannel.Microphone"/>.
/// </summary>
public enum VoiceSource
{
    /// <summary>Nothing. The microphone is closed.</summary>
    None,

    /// <summary>The microphone as it is.</summary>
    Microphone,

    /// <summary>
    /// The microphone sent through an <see cref="IExternalVoiceTransport"/>, such as a voice changer. When
    /// it fails the voice is silent; the unchanged microphone never takes its place.
    /// </summary>
    External,
}
