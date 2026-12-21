namespace SoundNation.Audio.Realtime;

/// <summary>
/// The reading side of a queue between two devices that run on different clocks, such as a
/// microphone and an output. It plays the queued audio back very slightly faster or slower so that
/// the queue stays near its target level, however long the two clocks run side by side.
/// </summary>
/// <remarks>
/// <para>
/// Two clocks that both claim 48 kHz differ by up to a few hundred parts per million. Without
/// correction the queue would slowly fill (growing delay) or empty (dropouts). Here a proportional
/// plus slow integral controller watches the smoothed queue level and sets a playback ratio of at
/// most ±0.5 %, which is inaudible; a 4-point cubic (Catmull-Rom) interpolator reads the queue at
/// that ratio.
/// </para>
/// <para>
/// When the queue runs dry, the output is silence and the corrector waits until the queue is back at
/// its target (one underrun is counted per episode). When the queue grows far past the target, for
/// example after the output stalled, it drops the excess at once and counts a resync.
/// </para>
/// <para>Reader thread only, except the read-only properties and <see cref="Close"/>. Never allocates after construction.</para>
/// </remarks>
internal sealed class DriftCorrector
{
    /// <summary>The largest playback-rate correction: ±0.5 %, a pitch change of under 9 cents.</summary>
    public const double MaxCorrection = 0.005;

    private const int Channels = AudioEngineFormat.ChannelCount;

    // Proportional gain per second of level error: 10 ms too full plays 0.1 % faster.
    private const double ProportionalGain = 0.1;

    // Integral gain, slow enough (tens of seconds) to keep the loop well damped; it removes the
    // steady-state offset that proportional control alone would leave.
    private const double IntegralGain = 0.002;

    // The level is smoothed over about a second: capture and render arrive in bursts of one device
    // period each, which makes the instantaneous level jump by a period.
    private const double SmoothingSeconds = 1.0;

    private readonly AudioRingBuffer _ring;
    private readonly int _sampleRate;
    private readonly int _targetFrames;
    private readonly int _resyncFrames;
    private readonly int _maxBlockFrames;

    // Frames taken from the ring, waiting to be interpolated: one frame of history before the read
    // position and the frames after it. Sized for the largest block at the fastest ratio.
    private readonly float[] _input;
    private int _inputFrames;
    private double _position;

    private bool _running;
    private double _smoothedLevel;
    private double _integral;
    private double _ratio = 1;
    private long _underruns;
    private long _resyncs;

    public DriftCorrector(AudioRingBuffer ring, int targetFrames, int maxBlockFrames, int sampleRate = AudioEngineFormat.SampleRate)
    {
        ArgumentNullException.ThrowIfNull(ring);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetFrames, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBlockFrames, 1);

        _ring = ring;
        _sampleRate = sampleRate;
        _targetFrames = targetFrames;
        _maxBlockFrames = maxBlockFrames;

        // Well past anything clock drift produces, and inside the ring so the writer rarely overflows.
        _resyncFrames = Math.Min(targetFrames + (sampleRate / 10), ring.CapacityFrames - maxBlockFrames);
        if (_resyncFrames <= targetFrames)
        {
            throw new ArgumentException("The ring is too small for this target and block size.", nameof(ring));
        }

        _input = new float[((int)Math.Ceiling(maxBlockFrames * (1 + MaxCorrection)) + 8) * Channels];
    }

    /// <summary>Gets the target queue level in frames.</summary>
    public int TargetFrames => _targetFrames;

    /// <summary>Gets a value indicating whether the queue has reached its target and audio is flowing.</summary>
    public bool IsRunning => Volatile.Read(ref _running);

    /// <summary>Gets the smoothed queue level in frames.</summary>
    public double SmoothedLevelFrames => Volatile.Read(ref _smoothedLevel);

    /// <summary>Gets the current playback ratio: above 1 drains the queue, below 1 lets it fill.</summary>
    public double Ratio => Volatile.Read(ref _ratio);

    /// <summary>Gets the number of times the queue ran dry while audio was flowing.</summary>
    public long Underruns => Volatile.Read(ref _underruns);

    /// <summary>Gets the number of times excess audio was dropped to get back to the target.</summary>
    public long Resyncs => Volatile.Read(ref _resyncs);

    /// <summary>Gets the lowest and highest queue level, in frames, seen at each read while running.</summary>
    public WindowedRange Level { get; } = new();

    /// <summary>
    /// Tells the queue's writer that nothing reads it any more, because the output has stopped. Any
    /// thread. The writer then skips the queue rather than fill it and count overruns.
    /// </summary>
    public void Close() => _ring.CloseReader();

    /// <summary>
    /// Fills <paramref name="destination"/> with interleaved stereo frames from the queue, or with
    /// silence while the queue is filling up.
    /// </summary>
    public void Read(Span<float> destination)
    {
        var frames = destination.Length / Channels;
        if (frames > _maxBlockFrames)
        {
            throw new ArgumentException("The block is larger than the corrector was sized for.", nameof(destination));
        }

        if (!_running && !TryStart(frames))
        {
            destination.Clear();
            return;
        }

        var level = _ring.AvailableToRead + (_inputFrames - _position);
        Level.Add(level);
        if (level > _resyncFrames)
        {
            // Far too full: drop the excess rather than take many seconds to drain it.
            _ring.Skip((int)(level - _targetFrames));
            level = _ring.AvailableToRead + (_inputFrames - _position);
            Volatile.Write(ref _smoothedLevel, level);
            Volatile.Write(ref _resyncs, _resyncs + 1);
        }

        UpdateRatio(level, frames);

        // The last output frame reads input frames floor(p) - 1 to floor(p) + 2.
        var needed = (int)(_position + ((frames - 1) * _ratio)) + 3;
        var missing = needed - _inputFrames;
        if (missing > 0)
        {
            var got = _ring.Read(_input.AsSpan(_inputFrames * Channels, missing * Channels));
            _inputFrames += got;
            if (got < missing)
            {
                // Ran dry. Silence, then wait for the queue to refill to the target.
                destination.Clear();
                Volatile.Write(ref _running, false);
                Volatile.Write(ref _underruns, _underruns + 1);
                return;
            }
        }

        Interpolate(destination, frames);
        Compact();
    }

    private bool TryStart(int frames)
    {
        // Start at the target, but never with less than this block reads at the fastest ratio: a
        // target shorter than one output request would otherwise run dry at once, every time.
        var startFrames = Math.Max(_targetFrames, (int)((frames - 1) * (1 + MaxCorrection)) + 3);
        var available = _ring.AvailableToRead;
        if (available < startFrames)
        {
            return false;
        }

        // Audio that piled up while waiting would only add delay.
        _ring.Skip(available - startFrames);

        // One frame of silent history before the first real frame.
        _input.AsSpan(0, Channels).Clear();
        _inputFrames = 1;
        _position = 1;
        Volatile.Write(ref _smoothedLevel, _ring.AvailableToRead);
        Volatile.Write(ref _running, true);
        return true;
    }

    private void UpdateRatio(double levelFrames, int frames)
    {
        var seconds = (double)frames / _sampleRate;
        var smoothed = _smoothedLevel + ((levelFrames - _smoothedLevel) * (1 - Math.Exp(-seconds / SmoothingSeconds)));
        var error = (smoothed - _targetFrames) / _sampleRate;

        _integral = Math.Clamp(_integral + (IntegralGain * error * seconds), -MaxCorrection, MaxCorrection);
        var correction = Math.Clamp((ProportionalGain * error) + _integral, -MaxCorrection, MaxCorrection);

        Volatile.Write(ref _smoothedLevel, smoothed);
        Volatile.Write(ref _ratio, 1 + correction);
    }

    private void Interpolate(Span<float> destination, int frames)
    {
        var input = _input;
        var position = _position;
        var ratio = _ratio;
        for (var frame = 0; frame < frames; frame++)
        {
            var index = (int)position;
            var t = (float)(position - index);
            var at = (index - 1) * Channels;
            for (var channel = 0; channel < Channels; channel++)
            {
                destination[(frame * Channels) + channel] = CatmullRom(
                    input[at + channel],
                    input[at + Channels + channel],
                    input[at + (2 * Channels) + channel],
                    input[at + (3 * Channels) + channel],
                    t);
            }

            position += ratio;
        }

        _position = position;
    }

    // Keeps one frame of history before the read position and moves it to the front.
    private void Compact()
    {
        var drop = (int)_position - 1;
        if (drop <= 0)
        {
            return;
        }

        var keep = _inputFrames - drop;
        _input.AsSpan(drop * Channels, keep * Channels).CopyTo(_input);
        _inputFrames = keep;
        _position -= drop;
    }

    private static float CatmullRom(float before, float at, float next, float after, float t)
    {
        var c1 = 0.5f * (next - before);
        var c2 = before - (2.5f * at) + (2f * next) - (0.5f * after);
        var c3 = (0.5f * (after - before)) + (1.5f * (at - next));
        return (((((c3 * t) + c2) * t) + c1) * t) + at;
    }
}
