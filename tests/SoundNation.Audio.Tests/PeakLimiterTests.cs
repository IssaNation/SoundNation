using SoundNation.Audio.Diagnostics;
using SoundNation.Audio.Mixing;

namespace SoundNation.Audio.Tests;

public sealed class PeakLimiterTests
{
    [Fact]
    public void SignalsBelowTheCeilingPassUnchanged()
    {
        var limiter = new PeakLimiter();
        var samples = new float[2 * 4800];
        var phase = 0.0;
        ToneGenerator.FillSine(samples, 1000, 0.5f, ref phase);
        var original = samples.ToArray();

        limiter.Process(samples);

        Assert.Equal(original, samples);
        Assert.Equal(1f, limiter.Gain);
    }

    [Fact]
    public void NoSampleEverPassesTheCeiling()
    {
        var limiter = new PeakLimiter();
        var samples = new float[2 * 48000];
        var phase = 0.0;

        // Four full-scale sounds on top of each other: four times over full scale.
        ToneGenerator.FillSine(samples, 220, 4f, ref phase);

        limiter.Process(samples);

        Assert.True(TestAudio.Peak(samples) <= PeakLimiter.DefaultCeiling);
        Assert.True(TestAudio.Peak(samples) > PeakLimiter.DefaultCeiling * 0.99f);
    }

    [Fact]
    public void ASingleSpikeIsLimitedOnItsOwnSample()
    {
        var limiter = new PeakLimiter();
        var samples = TestAudio.Constant(10, 0.1f);
        samples[10] = 3f;

        limiter.Process(samples);

        Assert.Equal(0.1f, samples[8]);
        Assert.Equal(PeakLimiter.DefaultCeiling, samples[10], 5);
    }

    [Fact]
    public void TheGainIsLinkedSoTheStereoImageStays()
    {
        var limiter = new PeakLimiter();
        float[] samples = [2f, 0.5f];

        limiter.Process(samples);

        Assert.Equal(4f, samples[0] / samples[1], 4);
    }

    [Fact]
    public void AfterTheHoldTheGainRecoversToUnity()
    {
        var limiter = new PeakLimiter(holdMilliseconds: 10, releaseMilliseconds: 50);
        float[] spike = [2f, 2f];
        limiter.Process(spike);
        var limitedGain = limiter.Gain;

        // During the 10 ms hold the gain stays down.
        limiter.Process(TestAudio.Constant(479, 0.1f));
        Assert.Equal(limitedGain, limiter.Gain);

        // Then it releases: after ten time constants it is back at unity.
        limiter.Process(TestAudio.Constant(24000, 0.1f));
        Assert.InRange(limiter.Gain, 0.9999f, 1f);
    }

    [Fact]
    public void NotANumberBecomesSilence()
    {
        var limiter = new PeakLimiter();
        float[] samples = [float.NaN, 0.5f, 0.25f, float.PositiveInfinity];

        limiter.Process(samples);

        Assert.Equal([0f, 0f, 0f, 0f], samples);
        Assert.Equal(1f, limiter.Gain);
    }

    [Fact]
    public void ProcessingDoesNotAllocate()
    {
        var limiter = new PeakLimiter();
        var samples = TestAudio.Constant(480, 2f);

        Assert.Equal(0, TestAudio.AllocatedBytes(() => limiter.Process(samples)));
    }
}
