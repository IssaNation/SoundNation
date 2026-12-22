using SoundNation.Audio.Loudness;
using SoundNation.Audio.Mixing;
using SoundNation.Core.Library;
using static SoundNation.Audio.Tests.Loudness.LoudnessSignals;

namespace SoundNation.Audio.Tests.Loudness;

/// <summary>
/// The numbered cases are from table 1 of EBU Tech 3341 (version 4, 2023). Its other cases need
/// surround sound, recorded programmes, or momentary and short-term loudness, which we do not have.
/// </summary>
public sealed class LoudnessMeterTests
{
    [Fact]
    public void Case1() => AssertLoudness(-23, Sine(1000, -23, 20));

    [Fact]
    public void Case2() => AssertLoudness(-33, Sine(1000, -33, 20));

    [Fact]
    public void Case3() => AssertLoudness(-23, [.. Sine(1000, -36, 10), .. Sine(1000, -23, 60), .. Sine(1000, -36, 10)]);

    [Fact]
    public void Case4() => AssertLoudness(
        -23,
        [.. Sine(1000, -72, 10), .. Sine(1000, -36, 10), .. Sine(1000, -23, 60), .. Sine(1000, -36, 10), .. Sine(1000, -72, 10)]);

    [Fact]
    public void Case5() => AssertLoudness(-23, [.. Sine(1000, -26, 20), .. Sine(1000, -20, 20.1), .. Sine(1000, -26, 20)]);

    [Theory]
    [InlineData(4, 0.50, 0, -6)] // case 15
    [InlineData(4, 0.50, 45, -6)] // case 16
    [InlineData(6, 0.50, 60, -6)] // case 17
    [InlineData(8, 0.50, 67.5, -6)] // case 18
    [InlineData(4, 1.41, 45, 3)] // case 19
    public void Cases15To19(int samplesPerPeriod, double amplitude, double phase, double expected) =>
        AssertTruePeak(expected, TaperedSine((double)TestAudio.Rate / samplesPerPeriod, amplitude, phase));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cases20To23(int offset) => AssertTruePeak(0, Burst(offset));

    [Fact]
    public void TheDefaultTargetIsMeasuredRight() => AssertLoudness(PlaybackGain.DefaultTargetLufs, Sine(1000, -18, 10));

    [Fact]
    public void TenDecibelsLessMeasureTenLess()
    {
        var samples = Noise(10, 0.3, seed: 5);
        var before = Measure(samples);
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] *= 0.31622777f;
        }

        var after = Measure(samples);

        Assert.Equal(-10, after.IntegratedLufs!.Value - before.IntegratedLufs!.Value, 0.01);
        Assert.Equal(-10, after.TruePeakDbtp!.Value - before.TruePeakDbtp!.Value, 0.01);
    }

    [Fact]
    public void OneChannelAloneIsThreeDecibelsLess()
    {
        var samples = Sine(1000, -23, 2);
        var both = Measure(samples).IntegratedLufs!.Value;
        for (var i = 1; i < samples.Length; i += 2)
        {
            samples[i] = 0;
        }

        Assert.Equal(both - 3.01, Measure(samples).IntegratedLufs!.Value, 0.02);
    }

    [Theory]
    [InlineData(0.2, -23)]
    [InlineData(0.02, -26.98)] // measured as 50 ms
    public void AShortSoundIsMeasuredByItsOwnLength(double seconds, double expected) =>
        AssertLoudness(expected, Sine(1000, -23, seconds));

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(0.2, 0.05)]
    [InlineData(0.4, 0.04)]
    [InlineData(0.4, 0.08)]
    public void SilenceAroundASoundChangesNothing(double seconds, double leadSeconds)
    {
        var tone = Sine(1000, -23, seconds);

        var alone = Measure(tone);
        var padded = Measure([.. Silence(leadSeconds), .. tone, .. Silence(1)]);

        Assert.Equal(alone.IntegratedLufs!.Value, padded.IntegratedLufs!.Value, 0.05);
        Assert.Equal(alone.TruePeakDbtp, padded.TruePeakDbtp);
        Assert.Equal(alone.AudibleStartFrame + (long)(leadSeconds * TestAudio.Rate), padded.AudibleStartFrame);
        Assert.Equal(alone.AudibleEndFrame + (long)(leadSeconds * TestAudio.Rate), padded.AudibleEndFrame);
    }

    [Fact]
    public void TheAudiblePartIsWhatIsAboveMinus60Decibels()
    {
        var samples = TestAudio.Constant(100, 0.0009f);
        samples[(2 * 10) + 1] = 0.0011f;
        samples[2 * 20] = -0.0011f;

        var measurement = Measure(samples);

        Assert.Equal((10, 21), (measurement.AudibleStartFrame, measurement.AudibleEndFrame));
    }

    [Fact]
    public void SilenceHasNoLoudnessAndNoPeak() =>
        Assert.Equal(new LoudnessMeasurement(null, null, 0, 0), Measure(Silence(2)));

    [Fact]
    public void ASoundTooQuietToHearHasNoLoudness()
    {
        var measurement = Measure(Sine(1000, -80, 2));

        Assert.Null(measurement.IntegratedLufs);
        Assert.Equal(-80, measurement.TruePeakDbtp!.Value, 0.1);
    }

    [Fact]
    public void NothingAtAllIsSilent() => Assert.Null(Measure([]).IntegratedLufs);

    [Fact]
    public void TheVectorPathAgreesWithThePlainOne()
    {
        var random = new Random(9);
        for (var length = 11; length < 200; length++)
        {
            var samples = Enumerable.Range(0, length).Select(_ => (random.NextSingle() * 2) - 1).ToArray();
            var difference = LoudnessMeter.InterpolatedPeak(samples) / (double)LoudnessMeter.InterpolatedPeakScalar(samples);
            if (length > 11)
            {
                Assert.Equal(0, 20 * Math.Log10(difference), 1e-4);
            }
        }
    }

    [Fact]
    public void APeakIsFoundWhereverItIs()
    {
        // Around the edges of the chunks the true peak is measured in.
        foreach (var frame in (int[])[0, 1, 4084, 4085, 4095, 4096, 4097, 8191, 9999])
        {
            var samples = new float[20_000];
            samples[(2 * frame) + 1] = 1f;
            if (frame + 1 < 10_000)
            {
                samples[(2 * frame) + 3] = 1f;
                Assert.True(Measure(samples).TruePeakDbtp > 1.5, $"Frame {frame}");
            }
            else
            {
                Assert.Equal(0, Measure(samples).TruePeakDbtp!.Value, 1e-6);
            }
        }
    }

    [Fact]
    public void MeasuringTwiceGivesTheSameBits()
    {
        var samples = Noise(3.3, 0.1, seed: 3);

        Assert.Equal(Measure(samples), Measure(samples));
    }

    [Fact]
    public void MeasuringNeedsLittleMemory()
    {
        var samples = Noise(30, 0.1, seed: 4);

        var allocated = TestAudio.AllocatedBytes(() => Measure(samples));

        Assert.True(allocated < 64 * 1024, $"Allocated {allocated} bytes.");
    }

    [Fact]
    public void MeasuringCanBeCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => LoudnessMeter.Measure(Sine(1000, -23, 1), cancellation.Token));
    }

    [Fact]
    public void NormalizationAimsAtTheLimitersCeiling() =>
        Assert.Equal(PlaybackGain.CeilingDbtp, 20 * Math.Log10(PeakLimiter.DefaultCeiling), 0.001);

    [Theory]
    [InlineData(4, 0)] // the samples hit the peaks
    [InlineData(4, 45)] // the peaks are between the samples
    [InlineData(48, 0)]
    public void ANormalizedSoundDoesNotReachTheLimiter(int samplesPerPeriod, double phase)
    {
        // Quiet noise with one loud moment: the true peak decides the gain, not the loudness.
        var samples = Noise(5, 0.01, seed: 6);
        TaperedSine((double)TestAudio.Rate / samplesPerPeriod, 0.8, phase).AsSpan(48_000, 96).CopyTo(samples.AsSpan(96_000));
        var measurement = Measure(samples);
        var analysis = new SoundAnalysis
        {
            FrameCount = samples.Length / 2,
            IntegratedLufs = measurement.IntegratedLufs,
            TruePeakDbtp = measurement.TruePeakDbtp,
        };
        var gain = PlaybackGain.Linear(analysis, volumeDb: 0, normalize: true);
        Assert.Equal(PlaybackGain.CeilingDbtp - measurement.TruePeakDbtp!.Value, 20 * Math.Log10(gain), 0.001);

        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] *= gain;
        }

        var limiter = new PeakLimiter();
        limiter.Process(samples);

        Assert.Equal(1f, limiter.Gain);
    }

    private static LoudnessMeasurement Measure(float[] samples) =>
        LoudnessMeter.Measure(samples, TestContext.Current.CancellationToken);

    private static void AssertLoudness(double expected, float[] samples) =>
        Assert.Equal(expected, Measure(samples).IntegratedLufs!.Value, 0.1);

    // The tolerance of Tech 3341: +0.2 and -0.4 dB.
    private static void AssertTruePeak(double expected, float[] samples) =>
        Assert.InRange(Measure(samples).TruePeakDbtp!.Value, expected - 0.4, expected + 0.2);
}
