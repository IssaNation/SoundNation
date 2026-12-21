namespace SoundNation.Audio.Diagnostics;

/// <summary>
/// Checks that a recorded test signal made of one or two known sine tones arrived whole: it measures
/// each tone's level and counts glitches (gaps, skips and clicks) in the stream.
/// </summary>
/// <remarks>
/// <para>
/// A sum of sines at known frequencies satisfies an exact linear recurrence: each sample is a fixed
/// combination of the previous ones (two per tone). The analyzer predicts every sample that way; the
/// prediction error is essentially zero for an intact signal, even through resampling, but jumps when
/// a stretch of audio is missing, repeated or replaced by silence. A glitch is a prediction error above
/// 5 % of the recent peak amplitude; errors within 20 ms of each other count as one glitch. Soft fades
/// (such as the engine's 5 ms ramps) stay well below that.
/// </para>
/// <para>
/// Levels are measured with the Goertzel algorithm over 100 ms blocks on the left channel, so pick
/// frequencies that are multiples of 10 Hz. <see cref="Process"/> allocates nothing and may run on a
/// capture thread; the counters can be read from any thread while it runs.
/// </para>
/// </remarks>
public sealed class ToneAnalyzer
{
    /// <summary>A prediction error above this fraction of the recent peak is a glitch.</summary>
    public const double GlitchThreshold = 0.05;

    private const int Channels = AudioEngineFormat.ChannelCount;

    // Signals below about -80 dBFS are treated as silence: nothing to check.
    private const double MinAmplitude = 1e-4;

    // The first blocks after the signal appears may hold its fade-in; levels skip them.
    private const int SettlingBlocks = 3;

    private readonly double[] _coefficients;
    private readonly double[] _history;
    private readonly int _order;
    private readonly int _refractoryFrames;
    private readonly int _peakBlockFrames;
    private readonly double _peakDecayPerBlock;
    private readonly int _levelBlockFrames;
    private readonly double[] _goertzelCoefficients;
    private readonly double[] _goertzelState;
    private readonly double[] _toneAmplitudeSum;
    private readonly double[] _toneAmplitudeMin;

    private long _frames;
    private long _glitches;
    private long _firstGlitchFrame = -1;
    private long _lastGlitchFrame = -1;
    private long _blocksWithSignal;
    private int _refractoryRemaining;
    private int _historyFilled;
    private double _heldPeak;
    private double _blockPeak;
    private int _blockFill;
    private int _levelFill;
    private double _levelBlockPeak;
    private long _levelBlocks;
    private double _maxErrorRatio;
    private double _peak;
    private double _sumSquares;

    /// <summary>
    /// Creates an analyzer for a signal made of the given tones.
    /// </summary>
    /// <param name="frequenciesHz">One or two tone frequencies in hertz.</param>
    /// <param name="sampleRate">The sample rate of the recording.</param>
    public ToneAnalyzer(IReadOnlyList<double> frequenciesHz, int sampleRate = AudioEngineFormat.SampleRate)
    {
        ArgumentNullException.ThrowIfNull(frequenciesHz);
        if (frequenciesHz.Count is < 1 or > 2)
        {
            throw new ArgumentException("Give one or two frequencies.", nameof(frequenciesHz));
        }

        Frequencies = [.. frequenciesHz];

        // Multiply (1 - 2cos(w) z^-1 + z^-2) for each tone: the filter that cancels exactly those sines.
        var polynomial = new double[] { 1 };
        foreach (var frequency in frequenciesHz)
        {
            var c = 2 * Math.Cos(2 * Math.PI * frequency / sampleRate);
            var next = new double[polynomial.Length + 2];
            for (var i = 0; i < polynomial.Length; i++)
            {
                next[i] += polynomial[i];
                next[i + 1] -= c * polynomial[i];
                next[i + 2] += polynomial[i];
            }

            polynomial = next;
        }

        _coefficients = polynomial;
        _order = polynomial.Length - 1;
        _history = new double[_order * Channels];

        _refractoryFrames = sampleRate / 50;
        _peakBlockFrames = sampleRate / 100;
        _peakDecayPerBlock = Math.Pow(10, -20.0 / 20 / 100);
        _levelBlockFrames = sampleRate / 10;
        _goertzelCoefficients = [.. frequenciesHz.Select(frequency => 2 * Math.Cos(2 * Math.PI * frequency / sampleRate))];
        _goertzelState = new double[frequenciesHz.Count * 2];
        _toneAmplitudeSum = new double[frequenciesHz.Count];
        _toneAmplitudeMin = [.. frequenciesHz.Select(_ => double.PositiveInfinity)];
    }

    /// <summary>Gets the tone frequencies being checked.</summary>
    public IReadOnlyList<double> Frequencies { get; }

    /// <summary>Gets the number of stereo frames analyzed.</summary>
    public long FramesAnalyzed => Volatile.Read(ref _frames);

    /// <summary>Gets the number of glitches found.</summary>
    public long Glitches => Volatile.Read(ref _glitches);

    /// <summary>Gets the position of the first glitch, in frames from the start of the analysis, or -1.</summary>
    public long FirstGlitchFrame => Volatile.Read(ref _firstGlitchFrame);

    /// <summary>Gets the position of the latest glitch, in frames from the start of the analysis, or -1.</summary>
    public long LastGlitchFrame => Volatile.Read(ref _lastGlitchFrame);

    /// <summary>Gets the largest prediction error seen, relative to the recent peak; under 0.01 is a clean signal.</summary>
    public double MaxErrorRatio => Volatile.Read(ref _maxErrorRatio);

    /// <summary>Gets the highest absolute sample, in dBFS.</summary>
    public double PeakDbfs => ToneGenerator.LinearToDbfs(Volatile.Read(ref _peak));

    /// <summary>Gets the RMS level of the left channel over everything analyzed, in dBFS.</summary>
    public double RmsDbfs
    {
        get
        {
            var frames = FramesAnalyzed;
            return frames == 0 ? double.NegativeInfinity : 10 * Math.Log10(Volatile.Read(ref _sumSquares) / frames);
        }
    }

    /// <summary>Gets the number of 100 ms blocks in which tone levels were measured: those with signal, after the first few.</summary>
    public long LevelBlocks => Volatile.Read(ref _levelBlocks);

    /// <summary>
    /// Gets a tone's mean peak amplitude over the measured blocks, in dBFS.
    /// </summary>
    /// <param name="index">The tone's position in <see cref="Frequencies"/>.</param>
    /// <returns>The level, or negative infinity if nothing was measured.</returns>
    public double ToneLevelDbfs(int index)
    {
        var blocks = LevelBlocks;
        return blocks == 0 ? double.NegativeInfinity : ToneGenerator.LinearToDbfs(Volatile.Read(ref _toneAmplitudeSum[index]) / blocks);
    }

    /// <summary>
    /// Gets a tone's lowest peak amplitude in any measured block, in dBFS. A dip shows a dropout too short or soft to count as a glitch.
    /// </summary>
    /// <param name="index">The tone's position in <see cref="Frequencies"/>.</param>
    /// <returns>The level, or negative infinity if nothing was measured.</returns>
    public double MinToneLevelDbfs(int index)
    {
        var min = Volatile.Read(ref _toneAmplitudeMin[index]);
        return double.IsPositiveInfinity(min) ? double.NegativeInfinity : ToneGenerator.LinearToDbfs(min);
    }

    /// <summary>
    /// Analyzes the next interleaved stereo samples.
    /// </summary>
    /// <param name="interleavedStereo">Left and right samples, alternating.</param>
    public void Process(ReadOnlySpan<float> interleavedStereo)
    {
        var frames = interleavedStereo.Length / Channels;
        for (var frame = 0; frame < frames; frame++)
        {
            var left = (double)interleavedStereo[frame * Channels];
            var right = (double)interleavedStereo[(frame * Channels) + 1];
            CheckPrediction(left, right, _frames + frame);
            Measure(left, right);
        }

        Volatile.Write(ref _frames, _frames + frames);
    }

    private void CheckPrediction(double left, double right, long position)
    {
        if (_historyFilled == _order && _heldPeak > MinAmplitude)
        {
            var error = Math.Max(Math.Abs(Predict(0, left)), Math.Abs(Predict(1, right)));
            var ratio = error / _heldPeak;
            if (ratio > _maxErrorRatio)
            {
                Volatile.Write(ref _maxErrorRatio, ratio);
            }

            if (_refractoryRemaining > 0)
            {
                _refractoryRemaining--;
            }
            else if (ratio > GlitchThreshold)
            {
                if (_glitches == 0)
                {
                    Volatile.Write(ref _firstGlitchFrame, position);
                }

                Volatile.Write(ref _lastGlitchFrame, position);
                Volatile.Write(ref _glitches, _glitches + 1);
                _refractoryRemaining = _refractoryFrames;
            }
        }

        // Shift the history: newest first.
        for (var i = _order - 1; i > 0; i--)
        {
            _history[i * Channels] = _history[(i - 1) * Channels];
            _history[(i * Channels) + 1] = _history[((i - 1) * Channels) + 1];
        }

        _history[0] = left;
        _history[1] = right;
        _historyFilled = Math.Min(_order, _historyFilled + 1);
    }

    // The filter output: zero for an intact sum of the tones.
    private double Predict(int channel, double sample)
    {
        var sum = _coefficients[0] * sample;
        for (var k = 1; k <= _order; k++)
        {
            sum += _coefficients[k] * _history[((k - 1) * Channels) + channel];
        }

        return sum;
    }

    private void Measure(double left, double right)
    {
        var magnitude = Math.Max(Math.Abs(left), Math.Abs(right));
        if (magnitude > _peak)
        {
            Volatile.Write(ref _peak, magnitude);
        }

        Volatile.Write(ref _sumSquares, _sumSquares + (left * left));

        // The held peak sets the glitch threshold: the highest 10 ms peak, falling 20 dB per second.
        _blockPeak = Math.Max(_blockPeak, magnitude);
        if (++_blockFill == _peakBlockFrames)
        {
            _heldPeak = Math.Max(_blockPeak, _heldPeak * _peakDecayPerBlock);
            _blockPeak = 0;
            _blockFill = 0;
        }

        for (var tone = 0; tone < _goertzelCoefficients.Length; tone++)
        {
            var s = left + (_goertzelCoefficients[tone] * _goertzelState[2 * tone]) - _goertzelState[(2 * tone) + 1];
            _goertzelState[(2 * tone) + 1] = _goertzelState[2 * tone];
            _goertzelState[2 * tone] = s;
        }

        _levelBlockPeak = Math.Max(_levelBlockPeak, magnitude);
        if (++_levelFill == _levelBlockFrames)
        {
            FinishLevelBlock();
        }
    }

    private void FinishLevelBlock()
    {
        var measured = _levelBlockPeak > MinAmplitude && ++_blocksWithSignal > SettlingBlocks;
        for (var tone = 0; tone < _goertzelCoefficients.Length; tone++)
        {
            var s1 = _goertzelState[2 * tone];
            var s2 = _goertzelState[(2 * tone) + 1];
            var power = (s1 * s1) + (s2 * s2) - (_goertzelCoefficients[tone] * s1 * s2);
            var amplitude = 2 * Math.Sqrt(Math.Max(0, power)) / _levelBlockFrames;
            if (measured)
            {
                Volatile.Write(ref _toneAmplitudeSum[tone], _toneAmplitudeSum[tone] + amplitude);
                if (amplitude < _toneAmplitudeMin[tone])
                {
                    Volatile.Write(ref _toneAmplitudeMin[tone], amplitude);
                }
            }

            _goertzelState[2 * tone] = 0;
            _goertzelState[(2 * tone) + 1] = 0;
        }

        if (measured)
        {
            Volatile.Write(ref _levelBlocks, _levelBlocks + 1);
        }

        _levelFill = 0;
        _levelBlockPeak = 0;
    }
}
