namespace SoundNation.Audio;

/// <summary>
/// What the voice bus is doing.
/// </summary>
public enum VoiceBusState
{
    /// <summary>The source is <see cref="VoiceSource.None"/>, or the engine is stopped.</summary>
    Off,

    /// <summary>The microphone is not running, so there is no voice.</summary>
    NoMicrophone,

    /// <summary>The microphone is passed through as it is.</summary>
    Microphone,

    /// <summary>The source is external, but there is no transport, or it failed.</summary>
    ExternalMissing,

    /// <summary>Waiting for the first audio of a session from the transport. Also the state while muted.</summary>
    ExternalStarting,

    /// <summary>The transport's audio is playing.</summary>
    ExternalRunning,

    /// <summary>The transport stopped delivering and has not answered the new session yet.</summary>
    ExternalStalled,
}
