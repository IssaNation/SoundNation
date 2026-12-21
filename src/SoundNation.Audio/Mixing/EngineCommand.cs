namespace SoundNation.Audio.Mixing;

/// <summary>
/// A request from the control side to one output's audio thread, passed by value through a
/// lock-free queue so sending it allocates nothing.
/// </summary>
/// <param name="Kind">What to do.</param>
/// <param name="Voice">The voice to start or stop.</param>
/// <param name="Clip">The clip to play, for <see cref="EngineCommandKind.Play"/>.</param>
/// <param name="Gain">The voice's linear gain, for <see cref="EngineCommandKind.Play"/>.</param>
/// <param name="Loop">Whether the voice repeats until stopped, for <see cref="EngineCommandKind.Play"/>.</param>
internal readonly record struct EngineCommand(
    EngineCommandKind Kind,
    VoiceId Voice,
    SoundClip? Clip = null,
    float Gain = 1f,
    bool Loop = false);
