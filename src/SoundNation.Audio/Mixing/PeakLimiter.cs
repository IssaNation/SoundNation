namespace SoundNation.Audio.Mixing;

/// <summary>
/// A stereo-linked peak limiter that keeps every output sample at or below a ceiling, so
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

    private const int Channels = AudioEngineFormat.ChannelCount;

    private readonly float _ceiling;
    private readonly int _holdFrames;
    private readonly float _releaseCoefficient;
    private int _holdRemaining;

    public PeakLimiter(
        float ceiling = DefaultCeiling,
        double holdMilliseconds = 10,
        double releaseMilliseconds = 150,
        int sampleRate = AudioEngineFormat.SampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ceiling);
        _ceiling = ceiling;
        _holdFrames = (int)(holdMilliseconds * sampleRate / 1000);

        // Each frame closes this fraction of the gap to unity gain: a time constant of releaseMilliseconds.
        _releaseCoefficient = (float)Math.Exp(-1000.0 / (releaseMilliseconds * sampleRate));
    }

    /// <summary>Gets the gain applied to the last frame: 1 when not limiting.</summary>
    public float Gain { get; private set; } = 1f;

    /// <summary>Limits interleaved stereo samples in place.</summary>
    public void Process(Span<float> interleaved)
    {
        var gain = Gain;
        for (var i = 0; i + 1 < interleaved.Length; i += Channels)
        {
            var left = interleaved[i];
            var right = interleaved[i + 1];
            var peak = Math.Max(Math.Abs(left), Math.Abs(right));
            if (!float.IsFinite(peak))
            {
                // Never pass NaN or infinity on to a device.
                interleaved[i] = 0f;
                interleaved[i + 1] = 0f;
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
            interleaved[i + 1] = Math.Clamp(right * gain, -_ceiling, _ceiling);
        }

        Gain = gain;
    }
}
