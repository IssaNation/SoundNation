using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// The effects on the voice: gain, low cut, noise suppression and gate, which clean it, then tone, compressor and limiter, which shape it.
/// </summary>
/// <remarks>
/// <para>
/// It belongs to one <see cref="VoiceBus"/> and runs on its thread, so the real-time rules apply to everything but the constructor. The
/// voice is mono in here. A voice changer works between the two halves, which is why they are two calls.
/// </para>
/// <para>
/// It is memory on the way to others: noise suppression alone holds back 20 ms and learns from seconds. So <see cref="Reset"/> makes it as
/// good as new: what comes out afterwards is, sample for sample, what a new chain makes of the same input. And each sample keeps the
/// time at which it was recorded.
/// </para>
/// <para>
/// A change of values takes one block, from those used for the block before to the newest ones.
/// </para>
/// </remarks>
internal sealed class VoiceChain
{
    /// <summary>The most frames it works on at a time, and exactly as many with noise suppression.</summary>
    public const int BlockFrames = INoiseSuppressor.FrameLength;

    /// <summary>The highest sample that is taken as it is; higher ones are cut.</summary>
    public const float MaxSample = 4f;

    /// <summary>The limiter's ceiling: -3 dBFS.</summary>
    public const float Ceiling = 0.70794578f;

    private const int Channels = AudioEngineFormat.ChannelCount;
    private const int DelayFrames = BlockFrames * INoiseSuppressor.DelayFrames;

    // The gate closes 6 dB below the level that opens it, as a part of the mean square.
    private const double GateCloses = 0.25118864;
    private const float GateAttack = 1000f / (2 * AudioEngineFormat.SampleRate);
    private const float GateRelease = 1000f / (120 * AudioEngineFormat.SampleRate);
    private const int GateHoldFrames = AudioEngineFormat.SampleRate * 180 / 1000;

    private const float Knee = 6f;
    private const float DecibelsToLog = 0.11512925f;

    // Not static: native code works statics out, and allocates them, when they are first used, which would be on the capture thread.
    private readonly double _levelRate = RateOf(milliseconds: 5);
    private readonly double _compressorAttack = RateOf(milliseconds: 10);
    private readonly double _compressorRelease = RateOf(milliseconds: 120);

    private readonly INoiseSuppressor _suppressor;
    private readonly PeakMeter _gateMeter;

    // The newest values, and those that each half used last.
    private VoiceChainValues _values = new(default);
    private VoiceChainValues _cleanedWith;
    private VoiceChainValues _shapedWith;

    // Noise suppression: the frame being collected, and the times of the frames inside the suppressor followed by those of this one.
    private readonly float[] _frame = new float[BlockFrames];
    private readonly long[] _frameTimes = new long[DelayFrames + BlockFrames];
    private int _collected;
    private int _framesUntilVoice;

    // What is ready.
    private readonly float[] _voice = new float[BlockFrames];
    private readonly long[] _times = new long[BlockFrames];
    private int _ready;

    private readonly Biquad _lowCut = new();
    private readonly Biquad[] _tone = [.. Enumerable.Range(0, VoiceChainValues.ToneBands).Select(_ => new Biquad())];
    private readonly PeakLimiter _limiter = new(Ceiling, channels: 1);

    // The levels are mean squares. The excess is how many dB the voice is above the compressor's threshold, as it follows the voice.
    private double _gateLevel;
    private bool _gateIsOpen;
    private int _gateHold;
    private float _gateGain;
    private double _compressorLevel;
    private double _excess;

    /// <param name="suppressor">What takes out noise. Only this chain uses it.</param>
    /// <param name="gateMeter">The meter for the level that the gate looks at.</param>
    public VoiceChain(INoiseSuppressor suppressor, PeakMeter gateMeter)
    {
        _suppressor = suppressor;
        _gateMeter = gateMeter;
        _cleanedWith = _values;
        _shapedWith = _values;
    }

    /// <summary>Gets the way of the current session.</summary>
    public VoiceWay Way => _values.Way;

    /// <summary>Gets how much later the voice comes out, in <see cref="AudioClock"/> units.</summary>
    public long Delay => Way == VoiceWay.Suppressed ? AudioClock.FromFrames(DelayFrames) : 0;

    /// <summary>
    /// Gets the voice that the last call of <see cref="Clean(ReadOnlySpan{float}, int, long)"/> got ready. It is empty while a frame is
    /// being collected or held back.
    /// </summary>
    public Span<float> Voice => _voice.AsSpan(0, _ready);

    /// <summary>Gets when each sample of <see cref="Voice"/> was recorded, on the <see cref="AudioClock"/>.</summary>
    public ReadOnlySpan<long> Times => _times.AsSpan(0, _ready);

    /// <summary>Starts a session, with nothing left of the one before.</summary>
    public void Begin(VoiceChainValues values)
    {
        _values = values;
        Reset();
        if (Way == VoiceWay.Untouched)
        {
            _gateMeter.Clear();
        }
    }

    /// <summary>Goes over to new values with the next block. Those that need another way wait for the session that comes with them.</summary>
    public void Use(VoiceChainValues values)
    {
        if (values.Way == Way)
        {
            _values = values;
        }
    }

    /// <summary>Forgets everything that went in, as if the chain were new.</summary>
    public void Reset()
    {
        _collected = 0;
        _framesUntilVoice = INoiseSuppressor.DelayFrames;
        _ready = 0;
        if (Way == VoiceWay.Suppressed)
        {
            _suppressor.Reset();
        }

        _cleanedWith = _values;
        _lowCut.Reset();
        _gateLevel = 0;
        _gateIsOpen = _values.GateThreshold == 0;
        _gateHold = 0;
        _gateGain = _gateIsOpen ? 1f : 0f;
        ResetShape();
    }

    /// <summary>Forgets what went through <see cref="Shape"/>.</summary>
    public void ResetShape()
    {
        _shapedWith = _values;
        foreach (var band in _tone)
        {
            band.Reset();
        }

        _compressorLevel = 0;
        _excess = 0;
        _limiter.Reset();
    }

    /// <summary>
    /// Takes frames from a packet, up to the end of a block, and cleans the block. What that gives is in <see cref="Voice"/>, until the
    /// next call.
    /// </summary>
    /// <param name="packet">Interleaved stereo samples.</param>
    /// <param name="from">The first frame of the packet to take.</param>
    /// <param name="captureTime">When the packet's first sample was recorded.</param>
    /// <returns>The number of frames taken.</returns>
    public int Clean(ReadOnlySpan<float> packet, int from, long captureTime)
    {
        var suppressed = Way == VoiceWay.Suppressed;
        var taken = Math.Min(BlockFrames - _collected, (packet.Length / Channels) - from);
        var samples = (suppressed ? _frame : _voice).AsSpan(_collected, taken);
        var times = suppressed ? _frameTimes.AsSpan(DelayFrames + _collected, taken) : _times.AsSpan(0, taken);
        for (var i = 0; i < taken; i++)
        {
            samples[i] = ToMono(packet[(from + i) * Channels], packet[((from + i) * Channels) + 1]);
            times[i] = captureTime + AudioClock.FromFrames(from + i);
        }

        if (!suppressed)
        {
            var before = _cleanedWith;
            _cleanedWith = _values;
            Amplify(samples, before);
            Gate(samples, before.GateThreshold, _values.GateThreshold);
            _ready = taken;
            return taken;
        }

        _ready = 0;
        _collected += taken;
        if (_collected == BlockFrames)
        {
            _collected = 0;
            CleanFrame();
        }

        return taken;
    }

    /// <summary>Shapes the voice in place: what was cleaned, or what a voice changer made of it. At most one block.</summary>
    public void Shape(Span<float> voice)
    {
        var before = _shapedWith;
        _shapedWith = _values;
        for (var band = 0; band < _tone.Length; band++)
        {
            _tone[band].Process(voice, before.Tone.ItemRef(band), _values.Tone.ItemRef(band));
        }

        Compress(voice, before.CompressorAmount, _values.CompressorAmount);
        _limiter.Process(voice);
    }

    private static double RateOf(double milliseconds) => 1 - Math.Exp(-1000 / (milliseconds * AudioEngineFormat.SampleRate));

    private static float ToMono(float left, float right)
    {
        // Halved first, so that two huge samples do not add up to infinity.
        var mono = (left * 0.5f) + (right * 0.5f);
        return float.IsFinite(mono) ? Math.Clamp(mono, -MaxSample, MaxSample) : 0f;
    }

    private void CleanFrame()
    {
        var before = _cleanedWith;
        _cleanedWith = _values;
        Amplify(_frame, before);
        _suppressor.Process(_frame, _voice, _values.Strength);

        _frameTimes.AsSpan(0, BlockFrames).CopyTo(_times);
        _frameTimes.AsSpan(BlockFrames).CopyTo(_frameTimes);
        if (_framesUntilVoice > 0)
        {
            // Nothing was recorded for what comes out now.
            _framesUntilVoice--;
            return;
        }

        Gate(_voice, before.GateThreshold, _values.GateThreshold);
        _ready = BlockFrames;
    }

    private void Amplify(Span<float> voice, VoiceChainValues before)
    {
        var step = (_values.Gain - before.Gain) / voice.Length;
        for (var i = 0; i < voice.Length; i++)
        {
            voice[i] *= before.Gain + (step * (i + 1));
        }

        _lowCut.Process(voice, before.LowCut, _values.LowCut);
    }

    private void Gate(Span<float> voice, double from, double to)
    {
        if (to > from)
        {
            // Turned on or up, it looks anew at whether the voice opens it. What an open gate lets through could keep it open for good.
            from = to;
            _gateIsOpen = false;
            _gateHold = 0;
        }

        var step = (to - from) / voice.Length;
        var highest = 0.0;
        for (var i = 0; i < voice.Length; i++)
        {
            _gateLevel += (((double)voice[i] * voice[i]) - _gateLevel) * _levelRate;
            highest = Math.Max(highest, _gateLevel);
            if (_gateLevel >= (from + (step * (i + 1))) * (_gateIsOpen ? GateCloses : 1))
            {
                _gateIsOpen = true;
                _gateHold = GateHoldFrames;
            }
            else if (_gateHold > 0)
            {
                _gateHold--;
            }
            else
            {
                _gateIsOpen = false;
            }

            _gateGain = _gateIsOpen ? Math.Min(1f, _gateGain + GateAttack) : Math.Max(0f, _gateGain - GateRelease);
            voice[i] *= _gateGain;
        }

        _gateLevel = Biquad.Settle(_gateLevel);
        _gateMeter.Update((float)Math.Sqrt(highest), voice.Length);
    }

    private void Compress(Span<float> voice, float from, float to)
    {
        // Straight from the old gain to the new one: the slope and the make-up gain belong together, and do not go up evenly with the amount.
        var slope = SlopeOf(from);
        var makeUp = MakeUpOf(from);
        var amount = from;
        var slopeStep = (SlopeOf(to) - slope) / voice.Length;
        var makeUpStep = (MakeUpOf(to) - makeUp) / voice.Length;
        var amountStep = (to - from) / voice.Length;
        for (var i = 0; i < voice.Length; i++)
        {
            slope += slopeStep;
            makeUp += makeUpStep;
            amount += amountStep;
            _compressorLevel += (((double)voice[i] * voice[i]) - _compressorLevel) * _levelRate;
            var above = (10 * MathF.Log10((float)_compressorLevel + 1e-20f)) + 18 + (8 * amount);
            var excess = above <= -Knee / 2 ? 0f
                : above >= Knee / 2 ? above
                : (above + (Knee / 2)) * (above + (Knee / 2)) / (2 * Knee);
            _excess += (excess - _excess) * (excess > _excess ? _compressorAttack : _compressorRelease);
            voice[i] *= MathF.Exp((makeUp - (slope * (float)_excess)) * DecibelsToLog);
        }

        _compressorLevel = Biquad.Settle(_compressorLevel);
        _excess = Biquad.Settle(_excess);

        // The ratio is 1 + 3 * amount. The slope is how many dB of each one above the threshold are taken away.
        static float SlopeOf(float amount) => 3 * amount / (1 + (3 * amount));

        static float MakeUpOf(float amount) => (2 * amount) + (8 * amount * SlopeOf(amount));
    }
}
