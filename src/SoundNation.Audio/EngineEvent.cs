namespace SoundNation.Audio;

/// <summary>
/// Something that happened in the engine, from <see cref="IAudioEngine.EventRaised"/>.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Voice">The sound that ended, for <see cref="EngineEventKind.VoiceEnded"/>.</param>
/// <param name="Tag">That sound's <see cref="PlayOptions.Tag"/>.</param>
/// <param name="Reason">Why it ended.</param>
public readonly record struct EngineEvent(
    EngineEventKind Kind,
    VoiceId Voice = default,
    long Tag = 0,
    VoiceEndReason Reason = default);
