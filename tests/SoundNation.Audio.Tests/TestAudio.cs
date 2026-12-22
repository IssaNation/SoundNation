using SoundNation.Audio.Realtime;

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

    /// <summary>Writes frames whose age does not matter to the test.</summary>
    public static int Write(this AudioRingBuffer ring, ReadOnlySpan<float> samples) => ring.Write(samples, captureTime: 0);

    /// <summary>Reads frames whose age does not matter to the test.</summary>
    public static int Read(this AudioRingBuffer ring, Span<float> destination) => ring.Read(destination, new long[destination.Length / 2]);

    /// <summary>Plays the queue's next block, or fades out, in a test where time stands still.</summary>
    /// <returns><see langword="false"/> when the block is silent.</returns>
    public static bool Read(this DriftCorrector queue, Span<float> destination, bool audible = true) =>
        queue.PlayAt(destination, now: 0, audible: audible);

    /// <summary>Plays the queue's next block, or fades out, as an output does at a given time.</summary>
    /// <returns><see langword="false"/> when the block is silent.</returns>
    public static bool PlayAt(this DriftCorrector queue, Span<float> destination, long now, long openedAt = long.MinValue, bool audible = true)
    {
        if (!queue.Read(destination, audible, now, openedAt) || !queue.MayPlay(now, openedAt))
        {
            return queue.FadeOut(destination, now);
        }

        queue.Played(destination);
        return true;
    }

    /// <summary>
    /// The bytes <paramref name="action"/> allocates on this thread, measured after a first run so
    /// that one-time initialization does not count. The least of three measured runs is returned: now
    /// and then a run is charged a few hundred bytes that the code under test did not allocate (seen
    /// in about one test run in ten), while code that does allocate does so on every run.
    /// </summary>
    public static long AllocatedBytes(Action action)
    {
        action();
        var least = long.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}
