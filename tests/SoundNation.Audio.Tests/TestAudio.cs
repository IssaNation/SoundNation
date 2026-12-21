namespace SoundNation.Audio.Tests;

/// <summary>
/// Signals and measurements shared by the audio tests.
/// </summary>
internal static class TestAudio
{
    public const int Rate = AudioEngineFormat.SampleRate;

    /// <summary>Interleaved stereo samples with the same value in every sample.</summary>
    public static float[] Constant(int frames, float value)
    {
        var samples = new float[frames * 2];
        Array.Fill(samples, value);
        return samples;
    }

    /// <summary>Interleaved stereo frames holding their own frame number, to check order and continuity.</summary>
    public static float[] Ramp(int frames, int start = 0)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[2 * i] = start + i;
            samples[(2 * i) + 1] = -(start + i);
        }

        return samples;
    }

    public static SoundClip ConstantClip(int frames, float value) => SoundClip.FromInterleavedStereo(Constant(frames, value));

    public static float Left(ReadOnlySpan<float> interleaved, int frame) => interleaved[2 * frame];

    public static float Right(ReadOnlySpan<float> interleaved, int frame) => interleaved[(2 * frame) + 1];

    public static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }

    /// <summary>
    /// The bytes <paramref name="action"/> allocates on this thread, measured on its second run so
    /// that one-time initialization does not count.
    /// </summary>
    public static long AllocatedBytes(Action action)
    {
        action();
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
