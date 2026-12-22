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
/// When the queue runs dry, the output fades to silence and the corrector waits until the queue is back
/// at its target. That counts as one underrun once audio flows again, and not before: a microphone that
/// went away for good is a lost device, not a glitch. When the queue grows far past the target, for
/// example after the output stalled, it drops the excess at once and counts a resync.
/// </para>
/// <para>
/// When a new <see cref="VoiceSession"/> begins, everything on its way is dropped, the frames kept for
/// interpolation included, and the queue fills again. That is not a glitch.
/// </para>
/// <para>
/// Every frame carries the time it was recorded, and it is checked here, when the block is made: whatever
/// held this thread or the microphone's up before, a frame older than <see cref="MaxAge"/> is not played,
/// nor one from before the output was opened to the voice. The queue is then dropped up to that frame and
/// fills again. Audio that is too old counts as a resync; a closed output that opens does not.
/// </para>
/// <para>
/// A block is played in two steps. <see cref="Read"/> makes it, and the caller, which knows whether the
/// voice is still allowed here, then plays it and says so with <see cref="Played"/>, or takes
/// <see cref="FadeOut"/> instead, which uses nothing but the last frame that was played.
/// </para>
/// <para>Reader thread only, except the read-only properties and <see cref="Close"/>. Never allocates after construction.</para>
/// </remarks>
internal sealed class DriftCorrector
{
    /// <summary>The largest playback-rate correction: ±0.5 %, a pitch change of under 9 cents.</summary>
    public const double MaxCorrection = 0.005;

    /// <summary>
    /// How much older than the queue's target a frame may be when it is played: 400 ms. The slowest wireless
    /// microphones take up to 250 ms to deliver, and the rest is for packets, and for threads and devices that
    /// are held up for around 100 ms. A source that takes time itself adds its latency.
    /// </summary>
    public const long AgeAllowance = AudioClock.TicksPerSecond * 4 / 10;

    private const int Channels = AudioEngineFormat.ChannelCount;

    // Proportional gain per second of level error: 10 ms too full plays 0.1 % faster.
    private const double ProportionalGain = 0.1;

    // Integral gain, slow enough (tens of seconds) to keep the loop well damped; it removes the
    // steady-state offset that proportional control alone would leave.
    private const double IntegralGain = 0.002;

    // The level is smoothed over about a second: capture and render arrive in bursts of one device
    // period each, which makes the instantaneous level jump by a period.
    private const double SmoothingSeconds = 1.0;

    // Fades where audio starts and where it stops short, so that neither clicks.
    private const int FadeFrames = AudioEngineFormat.SampleRate * 5 / 1000;

    private readonly AudioRingBuffer _ring;
    private readonly VoiceSession _session;
    private readonly int _sampleRate;
    private readonly int _targetFrames;
    private readonly int _resyncFrames;
    private readonly int _maxBlockFrames;

    // Frames taken from the ring, waiting to be interpolated: one frame of history before the read
    // position and the frames after it. Sized for the largest block at the fastest ratio.
    private readonly float[] _input;
    private readonly long[] _inputTimes;
    private int _inputFrames;
    private double _position;

    private int _enteredSession;
    private bool _inSession;
    private bool _retired;

    // When the oldest frame in the block made last was recorded.
    private long _blockTime;

    // The last frame played, faded out when audio stops short, unless it is too old by then; and what is
    // left of the fades.
    private float _lastLeft;
    private float _lastRight;
    private long _fadeOutUntil;
    private int _fadeOutRemaining;
    private int _fadeInRemaining;

    private bool _running;
    private bool _ranDry;
    private double _smoothedLevel;
    private double _integral;
    private double _ratio = 1;
    private long _underruns;
    private long _resyncs;

    public DriftCorrector(
        AudioRingBuffer ring,
        int targetFrames,
        int maxBlockFrames,
        int sampleRate = AudioEngineFormat.SampleRate,
        VoiceSession? session = null)
    {
        ArgumentNullException.ThrowIfNull(ring);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetFrames, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBlockFrames, 1);

        _ring = ring;
        _session = session ?? new VoiceSession();
        _sampleRate = sampleRate;
        _targetFrames = targetFrames;
        _maxBlockFrames = maxBlockFrames;

        // Well past anything clock drift produces, and inside the ring so the writer rarely overflows.
        _resyncFrames = Math.Min(targetFrames + (sampleRate / 10), ring.CapacityFrames - maxBlockFrames);
        if (_resyncFrames <= targetFrames)
        {
            throw new ArgumentException("The ring is too small for this target and block size.", nameof(ring));
        }

        _inputTimes = new long[(int)Math.Ceiling(maxBlockFrames * (1 + MaxCorrection)) + 8];
        _input = new float[_inputTimes.Length * Channels];
    }

    /// <summary>Gets the target queue level in frames.</summary>
    public int TargetFrames => _targetFrames;

    /// <summary>Gets a value indicating whether the queue has reached its target and audio is flowing.</summary>
    public bool IsRunning => Volatile.Read(ref _running);

    /// <summary>Gets the smoothed queue level in frames.</summary>
    public double SmoothedLevelFrames => Volatile.Read(ref _smoothedLevel);

    /// <summary>Gets the current playback ratio: above 1 drains the queue, below 1 lets it fill.</summary>
    public double Ratio => Volatile.Read(ref _ratio);

    /// <summary>Gets the number of times the queue ran dry while audio was flowing, and audio then resumed.</summary>
    public long Underruns => Volatile.Read(ref _underruns);

    /// <summary>Gets the number of times audio was dropped to get back to the target, or because it was too old.</summary>
    public long Resyncs => Volatile.Read(ref _resyncs);

    /// <summary>Gets the lowest and highest queue level, in frames, seen at each read while running.</summary>
    public WindowedRange Level { get; } = new();

    /// <summary>
    /// Tells the queue's writer that nothing reads it any more, because the output has stopped. Any
    /// thread. The writer then skips the queue rather than fill it and count overruns.
    /// </summary>
    public void Close() => _ring.CloseReader();

    /// <summary>
    /// Ends this queue for good, because another one takes its place: from now on it only fades out.
    /// </summary>
    public void Retire() => _retired = true;

    /// <summary>Gets a value indicating whether the last audio played has faded out completely.</summary>
    public bool HasFadedOut => !_running && _fadeOutRemaining == 0;

    /// <summary>Gets how old a frame of the current session may be when it is played, in <see cref="AudioClock"/> units.</summary>
    public long MaxAge => (_targetFrames * AudioClock.TicksPerSecond / _sampleRate) + AgeAllowance + _ring.SessionLatency;

    private bool IsFadingOut => _fadeOutRemaining is > 0 and < FadeFrames;

    /// <summary>
    /// Makes the next block from the queue. It is not to be heard before <see cref="MayPlay"/> has agreed.
    /// </summary>
    /// <param name="destination">Receives interleaved stereo frames; without a block, its content means nothing.</param>
    /// <param name="audible">
    /// Whether the block will be heard. If not, the queue advances all the same, so that it keeps its
    /// level, but no block is made of it.
    /// </param>
    /// <param name="now">The time, on the <see cref="AudioClock"/>.</param>
    /// <param name="openedAt">When the output was opened to the voice; older frames are not for it.</param>
    /// <returns><see langword="false"/> when there is no block, and only <see cref="FadeOut"/> is left.</returns>
    public bool Read(Span<float> destination, bool audible, long now, long openedAt)
    {
        var frames = destination.Length / Channels;
        if (frames > _maxBlockFrames)
        {
            throw new ArgumentException("The block is larger than the corrector was sized for.", nameof(destination));
        }

        if (frames == 0 || !EnterCurrentSession())
        {
            return false;
        }

        var notBefore = now - MaxAge;
        if (!_running)
        {
            _ring.SkipOlderThan(Math.Max(notBefore, openedAt));
            if (IsFadingOut || !TryStart(frames))
            {
                return false;
            }
        }

        var level = _ring.AvailableToRead + (_inputFrames - _position);
        Level.Add(level);
        var resync = level > _resyncFrames;
        if (resync)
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
            var got = _ring.Read(_input.AsSpan(_inputFrames * Channels, missing * Channels), _inputTimes.AsSpan(_inputFrames, missing));
            _inputFrames += got;
            if (got < missing)
            {
                // Ran dry. Fade out, then wait for the queue to refill to the target.
                Volatile.Write(ref _running, false);
                _ranDry = true;
                return false;
            }
        }

        _blockTime = OldestInput();
        if (_blockTime < notBefore || (audible && _blockTime < openedAt))
        {
            // Not to be heard, and the frames after it are hardly newer. Start over with what is new enough.
            Volatile.Write(ref _running, false);
            if (_blockTime < notBefore && !resync)
            {
                Volatile.Write(ref _resyncs, _resyncs + 1);
            }

            return false;
        }

        audible &= !IsFadingOut;
        if (audible)
        {
            Interpolate(destination, frames);
            FadeIn(destination, frames);
        }
        else
        {
            _position += frames * _ratio;
        }

        Compact();
        return audible;
    }

    /// <summary>
    /// Checks the block that <see cref="Read"/> made once more, right before it is played, because the thread
    /// can have been held up in between.
    /// </summary>
    /// <param name="now">The time, on the <see cref="AudioClock"/>.</param>
    /// <param name="openedAt">When the output was opened to the voice.</param>
    public bool MayPlay(long now, long openedAt) =>
        !_retired && _session.Id == _enteredSession && _blockTime >= Math.Max(now - MaxAge, openedAt);

    /// <summary>Takes note that the block was played, so that a later <see cref="FadeOut"/> goes on from its end.</summary>
    public void Played(ReadOnlySpan<float> block)
    {
        _lastLeft = block[^2];
        _lastRight = block[^1];
        _fadeOutUntil = _blockTime + MaxAge;
        _fadeOutRemaining = FadeFrames;
    }

    /// <summary>
    /// Lets the last frame that was played die away instead of cutting it off, over as many blocks as that
    /// takes. It uses no further audio from the queue, so nothing that must no longer be heard is played.
    /// </summary>
    /// <param name="destination">Receives the fade, or silence.</param>
    /// <param name="now">The time, on the <see cref="AudioClock"/>.</param>
    /// <returns><see langword="false"/> when all is silent.</returns>
    public bool FadeOut(Span<float> destination, long now)
    {
        destination.Clear();

        // Whatever comes next starts softly.
        _fadeInRemaining = FadeFrames;
        if (now > _fadeOutUntil)
        {
            _fadeOutRemaining = 0;
        }

        if (_fadeOutRemaining == 0)
        {
            return false;
        }

        for (var at = 0; at < destination.Length && _fadeOutRemaining > 0; at += Channels)
        {
            _fadeOutRemaining--;
            var gain = (float)_fadeOutRemaining / FadeFrames;
            destination[at] = _lastLeft * gain;
            destination[at + 1] = _lastRight * gain;
        }

        return true;
    }

    // Follows the voice session. A new one drops everything queued here, even while the writer has not
    // noticed the change yet.
    private bool EnterCurrentSession()
    {
        if (_retired)
        {
            Volatile.Write(ref _running, false);
            return false;
        }

        var session = _session.Id;
        if (session != _enteredSession)
        {
            _enteredSession = session;
            _inSession = false;
            _ranDry = false;
            Volatile.Write(ref _running, false);
        }

        return _inSession || (_inSession = _ring.TryEnterSession(session));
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
        _inputTimes[0] = long.MaxValue;
        _inputFrames = 1;
        _position = 1;
        _fadeInRemaining = FadeFrames;
        Volatile.Write(ref _smoothedLevel, _ring.AvailableToRead);
        Volatile.Write(ref _running, true);
        if (_ranDry)
        {
            _ranDry = false;
            Volatile.Write(ref _underruns, _underruns + 1);
        }

        return true;
    }

    private void FadeIn(Span<float> destination, int frames)
    {
        for (var frame = 0; frame < frames && _fadeInRemaining > 0; frame++, _fadeInRemaining--)
        {
            var gain = 1f - ((float)_fadeInRemaining / FadeFrames);
            destination[frame * Channels] *= gain;
            destination[(frame * Channels) + 1] *= gain;
        }
    }

    // Takes in the frames kept for interpolation too: they can be from before a pause of the whole PC.
    private long OldestInput()
    {
        var oldest = long.MaxValue;
        foreach (var time in _inputTimes.AsSpan(0, _inputFrames))
        {
            oldest = Math.Min(oldest, time);
        }

        return oldest;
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
        _inputTimes.AsSpan(drop, keep).CopyTo(_inputTimes);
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
