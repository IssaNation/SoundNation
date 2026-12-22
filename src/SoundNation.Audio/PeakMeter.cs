namespace SoundNation.Audio;

/// <summary>
/// A peak level meter written by an audio thread and read by any other thread without locks or
/// allocation. Levels are linear: 1.0 is full scale (0 dBFS).
/// </summary>
public sealed class PeakMeter
{
    // A meter needle falls by 20 dB per second, a common peak-meter ballistic.
    private const double FallDecibelsPerSecond = 20;

    private readonly double _fallPerFrameLog;

    // Floats stored as their bit patterns so they can be read and written atomically. Bit patterns
    // of non-negative floats sort like the numbers, which lets the maximum use integer compares.
    private int _displayBits;
    private int _maxBits;

    internal PeakMeter(int sampleRate = AudioEngineFormat.SampleRate)
    {
        _fallPerFrameLog = -FallDecibelsPerSecond / 20.0 * Math.Log(10) / sampleRate;
    }

    /// <summary>
    /// Gets the level to draw: the latest peak, falling back at 20 dB per second. Reading does
    /// not change it, so several readers can share a meter.
    /// </summary>
    public float Peak => BitConverter.Int32BitsToSingle(Volatile.Read(ref _displayBits));

    /// <summary>
    /// Returns the highest peak since the previous call and starts a new measurement. Meant for one
    /// reader, such as a diagnostics log.
    /// </summary>
    /// <returns>The highest linear peak since the previous call.</returns>
    public float TakeMaxPeak() => BitConverter.Int32BitsToSingle(Interlocked.Exchange(ref _maxBits, 0));

    /// <summary>
    /// Finds the highest absolute sample.
    /// </summary>
    internal static float PeakOf(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }

    /// <summary>
    /// Called by the audio thread once per block with that block's peak.
    /// </summary>
    internal void Update(float blockPeak, int frames)
    {
        blockPeak = float.IsFinite(blockPeak) ? Math.Abs(blockPeak) : 0f;

        var fallen = (float)(Peak * Math.Exp(_fallPerFrameLog * frames));
        Volatile.Write(ref _displayBits, BitConverter.SingleToInt32Bits(Math.Max(blockPeak, fallen)));

        // A compare-and-swap loop: lock-free, and it only repeats while a reader resets the maximum.
        var newBits = BitConverter.SingleToInt32Bits(blockPeak);
        var current = Volatile.Read(ref _maxBits);
        while (newBits > current)
        {
            var seen = Interlocked.CompareExchange(ref _maxBits, newBits, current);
            if (seen == current)
            {
                break;
            }

            current = seen;
        }
    }

    /// <summary>
    /// Sets the meter to silence, for example when the engine stops.
    /// </summary>
    internal void Clear()
    {
        Volatile.Write(ref _displayBits, 0);
        Volatile.Write(ref _maxBits, 0);
    }
}
