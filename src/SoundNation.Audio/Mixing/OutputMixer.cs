using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Mixing;

/// <summary>
/// Everything one output's audio thread computes for a block: it mixes the sounds and the voice bus
/// through their levels and sends, limits the result and updates the meter.
/// </summary>
/// <remarks>
/// Pure computation with no device code, so it is tested without hardware. Unless noted, audio thread
/// only, and it follows the real-time rules: no allocation, locks, logging or waiting after construction.
/// </remarks>
internal sealed class OutputMixer
{
    /// <summary>The largest block mixed in one pass; bigger requests are split. 4096 frames is 85 ms.</summary>
    public const int MaxBlockFrames = 4096;

    // The fade before the output is closed on purpose: 10 ms.
    private const int ClosingFadeFrames = AudioEngineFormat.SampleRate * 10 / 1000;

    // The limiter's gain creeps up to 1 without quite reaching it; this close, it no longer matters.
    private const float LimiterAtRest = 0.9999f;

    private const int Channels = AudioEngineFormat.ChannelCount;

    private readonly AudioOutputs _output;
    private readonly MixerParameters _parameters;
    private readonly PeakMeter _meter;
    private readonly TimeProvider _time;
    private readonly PeakLimiter _limiter = new();
    private readonly SmoothedGain _soundsGain = new();
    private readonly SmoothedGain _microphoneGain = new();
    private readonly float[] _soundsBuffer = new float[MaxBlockFrames * Channels];
    private readonly float[] _microphoneBuffer = new float[MaxBlockFrames * Channels];
    private int _rendersBeforeMicrophone;

    // The queue the control side wants read, and the one being read. They differ only until the old one
    // has faded out.
    private DriftCorrector? _nextMicrophone;
    private DriftCorrector? _microphone;

    private bool _closing;
    private int _closingFadeRemaining = ClosingFadeFrames;
    private int _activeVoices;

    /// <param name="output">The output this mixer feeds.</param>
    /// <param name="parameters">The levels, mutes and sends, shared with the control side.</param>
    /// <param name="meter">The output's meter.</param>
    /// <param name="time">The clock.</param>
    /// <param name="microphoneDelayRenders">
    /// How many renders pass before the microphone queue is first read. A device asks for its first
    /// buffers in a burst while its stream starts; reading the queue then would drain it at once.
    /// </param>
    public OutputMixer(AudioOutputs output, MixerParameters parameters, PeakMeter meter, TimeProvider time, int microphoneDelayRenders = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(microphoneDelayRenders);
        if (output is not (AudioOutputs.Me or AudioOutputs.Others))
        {
            throw new ArgumentOutOfRangeException(nameof(output), "A mixer feeds exactly one output.");
        }

        _output = output;
        _parameters = parameters;
        _meter = meter;
        _time = time;
        _rendersBeforeMicrophone = microphoneDelayRenders;
    }

    /// <summary>Gets the sounds playing here; see <see cref="Voice"/> for who may do what with them.</summary>
    public VoicePool Voices { get; } = new();

    /// <summary>Gets the number of sounds playing, as of the last block. Any thread.</summary>
    public int ActiveVoices => Volatile.Read(ref _activeVoices);

    /// <summary>Gets the limiter's current gain: 1 when it is not limiting.</summary>
    public float LimiterGain => _limiter.Gain;

    /// <summary>
    /// Sets the queue the voice bus is read from, or <see langword="null"/> for none. Control side. The
    /// old queue is not read again: what is in it is dropped, with a short fade so that it does not click.
    /// </summary>
    public void SetMicrophone(DriftCorrector? microphone) => Volatile.Write(ref _nextMicrophone, microphone);

    /// <summary>Fades everything out within 10 ms and stays silent, because the output is about to close. Any thread.</summary>
    public void FadeOutForClosing() => Volatile.Write(ref _closing, true);

    /// <summary>Fills <paramref name="destination"/> (interleaved stereo) with the next block of the mix.</summary>
    public void Render(Span<float> destination)
    {
        var readMicrophone = _rendersBeforeMicrophone == 0;
        if (!readMicrophone)
        {
            _rendersBeforeMicrophone--;
        }

        Volatile.Write(ref _activeVoices, Voices.CountActive());
        for (var offset = 0; offset < destination.Length; offset += MaxBlockFrames * Channels)
        {
            var length = Math.Min(MaxBlockFrames * Channels, destination.Length - offset);
            RenderBlock(destination.Slice(offset, length - (length % Channels)), readMicrophone);
        }
    }

    private void RenderBlock(Span<float> destination, bool readMicrophone)
    {
        var frames = destination.Length / Channels;
        destination.Clear();

        // Most of the time nothing plays and the microphone does not go to this output; then there is
        // nothing to mix or limit.
        var silent = !MixSounds(destination);
        silent &= !readMicrophone || !MixMicrophone(destination);
        if (!silent || _limiter.Gain < LimiterAtRest)
        {
            _limiter.Process(destination);
        }

        if (Volatile.Read(ref _closing))
        {
            FadeOutToClose(destination);
        }

        _meter.Update(silent ? 0f : PeakMeter.PeakOf(destination), frames);
    }

    private bool MixSounds(Span<float> destination)
    {
        var gain = _parameters.GetEffectiveGain(EngineChannel.Sounds, _output);
        if (_activeVoices == 0)
        {
            _soundsGain.Reset(gain);
            return false;
        }

        var sounds = _soundsBuffer.AsSpan(0, destination.Length);
        sounds.Clear();
        Voices.MixInto(sounds);
        _soundsGain.MixInto(sounds, destination, gain);
        return true;
    }

    private bool MixMicrophone(Span<float> destination)
    {
        var next = Volatile.Read(ref _nextMicrophone);
        if (next != _microphone)
        {
            _microphone?.Retire();
            if (_microphone is null || _microphone.HasFadedOut)
            {
                _microphone = next;
            }
        }

        // While it is closed to the voice, an output reads the queue only to keep its level.
        var settings = _parameters.Microphone;
        var microphone = _microphoneBuffer.AsSpan(0, destination.Length);
        if (_microphone?.Read(microphone, settings.GainTo(_output) != 0f, AudioClock.Now(_time), settings.OpenedAt(_output)) == true)
        {
            // What counts is whether the block may be heard now, after the queue was read: this thread can
            // have been held up at any point. The settings come first. Whoever opens an output begins a new
            // session before that, so if they say it is open, the queue sees that session too.
            settings = _parameters.Microphone;
            var gain = settings.GainTo(_output);
            if (gain != 0f
                && _microphone.MayPlay(AudioClock.Now(_time), settings.OpenedAt(_output))
                && Volatile.Read(ref _nextMicrophone) == _microphone)
            {
                _microphoneGain.MixInto(microphone, destination, gain);
                _microphone.Played(microphone);
                return true;
            }
        }

        // Nothing from the queue may be heard. What was heard last fades out at the gain it had.
        if (_microphone?.FadeOut(microphone, AudioClock.Now(_time)) == true)
        {
            _microphoneGain.MixInto(microphone, destination, _microphoneGain.Current);
            return true;
        }

        _microphoneGain.Reset(_parameters.Microphone.GainTo(_output));
        return false;
    }

    private void FadeOutToClose(Span<float> destination)
    {
        for (var at = 0; at < destination.Length; at += Channels)
        {
            if (_closingFadeRemaining > 0)
            {
                _closingFadeRemaining--;
            }

            var gain = (float)_closingFadeRemaining / ClosingFadeFrames;
            destination[at] *= gain;
            destination[at + 1] *= gain;
        }
    }
}
