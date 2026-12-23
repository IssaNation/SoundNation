namespace SoundNation.Audio.Mixing;

/// <summary>
/// A peak limiter, linked over its channels, that keeps every output sample at or below a ceiling, so
/// overlapping sounds never clip.
/// </summary>
/// <remarks>
/// Deliberately simple: no look-ahead, so it adds no delay. A sample that would pass the ceiling
/// lowers the gain at once, the gain holds for a short time, then recovers smoothly. Signals
/// that stay below the ceiling pass through unchanged. Instant attack can colour very loud,
/// low-pitched overlaps; that is the price of zero latency and a few lines of code.
/// </remarks>
internal sealed class PeakLimiter
{
    /// <summary>The default ceiling: -1 dBFS, which leaves room for conversions after the engine.</summary>
    public const float DefaultCeiling = 0.8912509f;

    private readonly float _ceiling;
    private readonly int _holdFrames;
    private readonly float _releaseCoefficient;
    private readonly int _channels;
    private int _holdRemaining;

    public PeakLimiter(
        float ceiling = DefaultCeiling,
        double holdMilliseconds = 10,
        double releaseMilliseconds = 150,
        int sampleRate = AudioEngineFormat.SampleRate,
        int channels = AudioEngineFormat.ChannelCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ceiling);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 2);
        _ceiling = ceiling;
        _channels = channels;
        _holdFrames = (int)(holdMilliseconds * sampleRate / 1000);

        // Each frame closes this fraction of the gap to unity gain: a time constant of releaseMilliseconds.
        _releaseCoefficient = (float)Math.Exp(-1000.0 / (releaseMilliseconds * sampleRate));
    }

    /// <summary>Gets the gain applied to the last frame: 1 when not limiting.</summary>
    public float Gain { get; private set; } = 1f;

    /// <summary>Forgets what it has limited.</summary>
    public void Reset()
    {
        Gain = 1f;
        _holdRemaining = 0;
    }

    /// <summary>Limits interleaved samples in place.</summary>
    public void Process(Span<float> interleaved)
    {
        var gain = Gain;

        // With one channel, both are the same sample.
        var toRight = _channels - 1;
        for (var i = 0; i + toRight < interleaved.Length; i += _channels)
        {
            var left = interleaved[i];
            var right = interleaved[i + toRight];
            var peak = Math.Max(Math.Abs(left), Math.Abs(right));
            if (!float.IsFinite(peak))
            {
                // Never pass NaN or infinity on to a device.
                interleaved[i] = 0f;
                interleaved[i + toRight] = 0f;
                continue;
            }

            if (_holdRemaining > 0)
            {
                _holdRemaining--;
            }
            else if (gain < 1f)
            {
                gain = 1f - ((1f - gain) * _releaseCoefficient);
            }

            if (peak * gain > _ceiling)
            {
                gain = _ceiling / peak;
                _holdRemaining = _holdFrames;
            }

            // The clamp only absorbs float rounding in ceiling / peak * sample.
            interleaved[i] = Math.Clamp(left * gain, -_ceiling, _ceiling);
            interleaved[i + toRight] = Math.Clamp(right * gain, -_ceiling, _ceiling);
        }

        Gain = gain;
    }
}
