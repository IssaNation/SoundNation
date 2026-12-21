namespace SoundNation.Audio.Mixing;

/// <summary>
/// The channel levels, mutes and sends, shared by the control side and both audio threads.
/// </summary>
/// <remarks>
/// Each value is a single float or bool, written and read atomically with volatile access, so the
/// audio threads always see the latest setting without a lock or a queue. The audio threads ramp
/// to a new value over one block (<see cref="SmoothedGain"/>), so changes never click.
/// </remarks>
internal sealed class MixerParameters
{
    private const int ChannelCount = 2;
    private const int OutputCount = 2;

    private readonly float[] _levels = new float[ChannelCount];
    private readonly bool[] _muted = new bool[ChannelCount];
    private readonly float[] _sends = new float[ChannelCount * OutputCount];

    public MixerParameters()
    {
        _levels[(int)EngineChannel.Microphone] = 1f;
        _levels[(int)EngineChannel.Sounds] = 1f;

        // Hearing your own microphone is opt-in; the soundboard plays to both by default.
        _sends[SendIndex(EngineChannel.Microphone, AudioOutputs.Me)] = 0f;
        _sends[SendIndex(EngineChannel.Microphone, AudioOutputs.Others)] = 1f;
        _sends[SendIndex(EngineChannel.Sounds, AudioOutputs.Me)] = 1f;
        _sends[SendIndex(EngineChannel.Sounds, AudioOutputs.Others)] = 1f;
    }

    public float GetLevel(EngineChannel channel) => Volatile.Read(ref _levels[ChannelIndex(channel)]);

    public void SetLevel(EngineChannel channel, float level) => Volatile.Write(ref _levels[ChannelIndex(channel)], level);

    public bool IsMuted(EngineChannel channel) => Volatile.Read(ref _muted[ChannelIndex(channel)]);

    public void SetMuted(EngineChannel channel, bool muted) => Volatile.Write(ref _muted[ChannelIndex(channel)], muted);

    /// <summary>Gets the send level from a channel to one output (<see cref="AudioOutputs.Me"/> or <see cref="AudioOutputs.Others"/>).</summary>
    public float GetSend(EngineChannel channel, AudioOutputs output) => Volatile.Read(ref _sends[SendIndex(channel, output)]);

    /// <summary>Sets the send level from a channel to each output in <paramref name="outputs"/>.</summary>
    public void SetSend(EngineChannel channel, AudioOutputs outputs, float level)
    {
        if (outputs.HasFlag(AudioOutputs.Me))
        {
            Volatile.Write(ref _sends[SendIndex(channel, AudioOutputs.Me)], level);
        }

        if (outputs.HasFlag(AudioOutputs.Others))
        {
            Volatile.Write(ref _sends[SendIndex(channel, AudioOutputs.Others)], level);
        }
    }

    /// <summary>The gain from a channel to one output: level times send, or 0 when muted.</summary>
    public float GetEffectiveGain(EngineChannel channel, AudioOutputs output) =>
        IsMuted(channel) ? 0f : GetLevel(channel) * GetSend(channel, output);

    private static int ChannelIndex(EngineChannel channel) => channel switch
    {
        EngineChannel.Microphone => 0,
        EngineChannel.Sounds => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(channel)),
    };

    private static int SendIndex(EngineChannel channel, AudioOutputs output) =>
        (ChannelIndex(channel) * OutputCount) + output switch
        {
            AudioOutputs.Me => 0,
            AudioOutputs.Others => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(output), "A send goes to exactly one output."),
        };
}
