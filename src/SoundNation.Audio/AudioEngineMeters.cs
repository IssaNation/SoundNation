namespace SoundNation.Audio;

/// <summary>
/// The engine's level meters. The same instances live as long as the engine, across starts and
/// stops, so a view can bind to them once.
/// </summary>
public sealed class AudioEngineMeters
{
    internal AudioEngineMeters()
    {
    }

    /// <summary>
    /// Gets the meter for what you hear, measured after the limiter.
    /// </summary>
    public PeakMeter Me { get; } = new();

    /// <summary>
    /// Gets the meter for what others hear, measured after the limiter.
    /// </summary>
    public PeakMeter Others { get; } = new();

    /// <summary>
    /// Gets the meter for the microphone as captured, before its level and sends.
    /// </summary>
    public PeakMeter Microphone { get; } = new();

    /// <summary>
    /// Gets the meter for the voice bus: the microphone or the changed voice, before its level, mute and sends.
    /// </summary>
    public PeakMeter Voice { get; } = new();

    /// <summary>
    /// Gets the meter for what the gate of the voice effects looks at: after the gain and noise suppression. It is silent while
    /// no effect is on. Compare it with <see cref="Core.Voice.VoiceEffects.GateThreshold"/>.
    /// </summary>
    public PeakMeter Gate { get; } = new();

    internal PeakMeter For(AudioOutputs output) => output == AudioOutputs.Me ? Me : Others;

    internal void Clear()
    {
        Me.Clear();
        Others.Clear();
        Microphone.Clear();
        Voice.Clear();
        Gate.Clear();
    }
}
