namespace SoundNation.Audio.Diagnostics;

/// <summary>
/// Makes test tones in the engine format, for self-tests and for proving a route with a quiet tone.
/// </summary>
public static class ToneGenerator
{
    // Raised-cosine edges on pulses, so the tone itself never clicks.
    private const double PulseEdgeSeconds = 0.005;

    /// <summary>
    /// Converts a level in dBFS (decibels relative to full scale) to a linear amplitude.
    /// </summary>
    /// <param name="dbfs">The level, for example -30.</param>
    /// <returns>The linear amplitude, for example 0.0316.</returns>
    public static float DbfsToLinear(double dbfs) => (float)Math.Pow(10, dbfs / 20);

    /// <summary>
    /// Converts a linear amplitude to dBFS. Silence is negative infinity.
    /// </summary>
    /// <param name="linear">The linear amplitude.</param>
    /// <returns>The level in dBFS.</returns>
    public static double LinearToDbfs(double linear) => 20 * Math.Log10(linear);

    /// <summary>
    /// Creates a sine tone, the same on both channels, that loops without a seam: its length is a
    /// whole number of cycles at 48 kHz, as close to <paramref name="approximateDuration"/> as possible.
    /// </summary>
    /// <param name="frequencyHz">The frequency in whole hertz, from 1 to 20000.</param>
    /// <param name="peakDbfs">The peak level in dBFS, at most 0.</param>
    /// <param name="approximateDuration">The wanted length.</param>
    /// <returns>The clip.</returns>
    public static SoundClip CreateLoopingTone(int frequencyHz, double peakDbfs, TimeSpan approximateDuration)
    {
        ValidateFrequency(frequencyHz);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(peakDbfs, 0);

        // The tone repeats exactly every SampleRate / gcd(SampleRate, f) samples.
        var cycleFrames = AudioEngineFormat.SampleRate / Gcd(AudioEngineFormat.SampleRate, frequencyHz);
        var frames = Math.Max(1, (int)Math.Round(approximateDuration.TotalSeconds * AudioEngineFormat.SampleRate / cycleFrames)) * cycleFrames;

        var samples = new float[frames * AudioEngineFormat.ChannelCount];
        var phase = 0.0;
        FillSine(samples, frequencyHz, DbfsToLinear(peakDbfs), ref phase);
        return SoundClip.FromInterleavedStereo(samples);
    }

    /// <summary>
    /// Creates a looping pulse: a tone with soft edges, then silence, repeating every <paramref name="period"/>.
    /// </summary>
    /// <param name="frequencyHz">The frequency in whole hertz, from 1 to 20000.</param>
    /// <param name="peakDbfs">The peak level in dBFS, at most 0.</param>
    /// <param name="toneDuration">How long each pulse sounds, including its 5 ms edges.</param>
    /// <param name="period">The time from one pulse to the next.</param>
    /// <returns>The clip.</returns>
    public static SoundClip CreatePulse(int frequencyHz, double peakDbfs, TimeSpan toneDuration, TimeSpan period)
    {
        ValidateFrequency(frequencyHz);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(peakDbfs, 0);
        var toneFrames = AudioEngineFormat.ToFrames(toneDuration);
        var periodFrames = AudioEngineFormat.ToFrames(period);
        var edgeFrames = (int)(PulseEdgeSeconds * AudioEngineFormat.SampleRate);
        if (toneFrames < 2 * edgeFrames || periodFrames < toneFrames)
        {
            throw new ArgumentException("The tone must be at least 10 ms and no longer than the period.", nameof(toneDuration));
        }

        var samples = new float[periodFrames * AudioEngineFormat.ChannelCount];
        var phase = 0.0;
        FillSine(samples.AsSpan(0, toneFrames * AudioEngineFormat.ChannelCount), frequencyHz, DbfsToLinear(peakDbfs), ref phase);
        for (var frame = 0; frame < edgeFrames; frame++)
        {
            var gain = (float)(0.5 - (0.5 * Math.Cos(Math.PI * frame / edgeFrames)));
            for (var channel = 0; channel < AudioEngineFormat.ChannelCount; channel++)
            {
                samples[(frame * AudioEngineFormat.ChannelCount) + channel] *= gain;
                samples[((toneFrames - 1 - frame) * AudioEngineFormat.ChannelCount) + channel] *= gain;
            }
        }

        return SoundClip.FromInterleavedStereo(samples);
    }

    /// <summary>
    /// Writes a continuous sine tone into interleaved stereo samples, carrying the phase from one call
    /// to the next so consecutive blocks join without a seam. Allocation-free, for audio threads.
    /// </summary>
    /// <param name="interleavedStereo">The samples to overwrite.</param>
    /// <param name="frequencyHz">The frequency in hertz.</param>
    /// <param name="amplitude">The linear peak amplitude.</param>
    /// <param name="phase">The phase in cycles (0 to 1), updated for the next block.</param>
    public static void FillSine(Span<float> interleavedStereo, double frequencyHz, float amplitude, ref double phase)
    {
        var step = frequencyHz / AudioEngineFormat.SampleRate;
        for (var i = 0; i + 1 < interleavedStereo.Length; i += AudioEngineFormat.ChannelCount)
        {
            var value = amplitude * (float)Math.Sin(2 * Math.PI * phase);
            interleavedStereo[i] = value;
            interleavedStereo[i + 1] = value;
            phase += step;
            if (phase >= 1)
            {
                phase -= 1;
            }
        }
    }

    private static void ValidateFrequency(int frequencyHz)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frequencyHz, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frequencyHz, 20000);
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }
}
