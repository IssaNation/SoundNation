using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Mixing;

/// <summary>
/// Everything one output's audio thread computes for a block: it applies queued commands, mixes the
/// sounds and the microphone through their levels and sends, limits the result and updates the meter.
/// </summary>
/// <remarks>
/// Pure computation with no device code, so it is tested without hardware. Audio thread only, and
/// it follows the real-time rules: no allocation, locks, logging or waiting after construction.
/// </remarks>
internal sealed class OutputMixer
{
    /// <summary>The largest block mixed in one pass; bigger requests are split. 4096 frames is 85 ms.</summary>
    public const int MaxBlockFrames = 4096;

    // Enough for any burst of commands between two callbacks; each further one is counted as dropped.
    private const int MaxCommandsPerBlock = 256;

    private const int Channels = AudioEngineFormat.ChannelCount;

    private readonly AudioOutputs _output;
    private readonly MixerParameters _parameters;
    private readonly DriftCorrector? _microphone;
    private readonly PeakMeter _meter;
    private readonly VoicePool _voices;
    private readonly PeakLimiter _limiter = new();
    private readonly SmoothedGain _soundsGain = new();
    private readonly SmoothedGain _microphoneGain = new();
    private readonly float[] _soundsBuffer = new float[MaxBlockFrames * Channels];
    private readonly float[] _microphoneBuffer = new float[MaxBlockFrames * Channels];
    private int _rendersBeforeMicrophone;

    /// <param name="output">The output this mixer feeds.</param>
    /// <param name="parameters">The levels, mutes and sends, shared with the control side.</param>
    /// <param name="meter">The output's meter.</param>
    /// <param name="microphone">The microphone queue for this output, if there is a microphone.</param>
    /// <param name="microphoneDelayRenders">
    /// How many renders pass before the microphone queue is first read. A device asks for its first
    /// buffers in a burst while its stream starts; reading the queue then would drain it at once.
    /// </param>
    /// <param name="voiceCapacity">The most sounds that can play at once.</param>
    /// <param name="commandCapacity">The size of the command queue.</param>
    public OutputMixer(
        AudioOutputs output,
        MixerParameters parameters,
        PeakMeter meter,
        DriftCorrector? microphone = null,
        int microphoneDelayRenders = 0,
        int voiceCapacity = VoicePool.DefaultCapacity,
        int commandCapacity = MaxCommandsPerBlock)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(microphoneDelayRenders);
        if (output is not (AudioOutputs.Me or AudioOutputs.Others))
        {
            throw new ArgumentOutOfRangeException(nameof(output), "A mixer feeds exactly one output.");
        }

        _output = output;
        _parameters = parameters;
        _meter = meter;
        _microphone = microphone;
        _rendersBeforeMicrophone = microphoneDelayRenders;
        _voices = new VoicePool(voiceCapacity);
        Commands = new SpscQueue<EngineCommand>(commandCapacity);
    }

    /// <summary>Gets the queue the control side sends commands through. This mixer is its only consumer.</summary>
    public SpscQueue<EngineCommand> Commands { get; }

    /// <summary>Gets the microphone queue reader, or <see langword="null"/> without a microphone.</summary>
    public DriftCorrector? Microphone => _microphone;

    /// <summary>Gets the number of voices playing. Written by the audio thread; a snapshot elsewhere.</summary>
    public int ActiveVoices { get; private set; }

    /// <summary>Gets the number of sounds not started because every voice was busy.</summary>
    public long VoicesRejected => _voices.Rejected;

    /// <summary>Gets the limiter's current gain: 1 when it is not limiting.</summary>
    public float LimiterGain => _limiter.Gain;

    /// <summary>Fills <paramref name="destination"/> (interleaved stereo) with the next block of the mix.</summary>
    public void Render(Span<float> destination)
    {
        ApplyCommands();
        var readMicrophone = _rendersBeforeMicrophone == 0;
        if (!readMicrophone)
        {
            _rendersBeforeMicrophone--;
        }

        for (var offset = 0; offset < destination.Length; offset += MaxBlockFrames * Channels)
        {
            var length = Math.Min(MaxBlockFrames * Channels, destination.Length - offset);
            RenderBlock(destination.Slice(offset, length - (length % Channels)), readMicrophone);
        }

        ActiveVoices = _voices.ActiveCount;
    }

    private void ApplyCommands()
    {
        for (var i = 0; i < MaxCommandsPerBlock && Commands.TryDequeue(out var command); i++)
        {
            switch (command.Kind)
            {
                case EngineCommandKind.Play when command.Clip is not null:
                    _voices.Start(command.Voice, command.Clip, command.Gain, command.Loop);
                    break;
                case EngineCommandKind.Stop:
                    _voices.Stop(command.Voice);
                    break;
                case EngineCommandKind.StopAll:
                    _voices.StopAll();
                    break;
            }
        }
    }

    private void RenderBlock(Span<float> destination, bool readMicrophone)
    {
        var frames = destination.Length / Channels;
        destination.Clear();

        var sounds = _soundsBuffer.AsSpan(0, destination.Length);
        sounds.Clear();
        _voices.MixInto(sounds);
        _soundsGain.MixInto(sounds, destination, _parameters.GetEffectiveGain(EngineChannel.Sounds, _output));

        if (_microphone is not null && readMicrophone)
        {
            // Always read, even when this output's send is off, so the queue keeps its level.
            var microphone = _microphoneBuffer.AsSpan(0, destination.Length);
            _microphone.Read(microphone);
            _microphoneGain.MixInto(microphone, destination, _parameters.GetEffectiveGain(EngineChannel.Microphone, _output));
        }

        _limiter.Process(destination);
        _meter.Update(Peak(destination), frames);
    }

    private static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }
}
