using SoundNation.Audio.Diagnostics;

namespace SoundNation.Audio.Tests;

public sealed class ToneAnalyzerTests
{
    [Fact]
    public void ACleanToneHasNoGlitchesAndItsLevelIsMeasured()
    {
        var analyzer = new ToneAnalyzer([1000]);
        var clip = ToneGenerator.CreateLoopingTone(1000, -30, TimeSpan.FromSeconds(1));

        for (var i = 0; i < 5; i++)
        {
            analyzer.Process(clip.ToArray());
        }

        Assert.Equal(0, analyzer.Glitches);
        Assert.True(analyzer.MaxErrorRatio < 1e-4, $"max prediction error {analyzer.MaxErrorRatio}");
        Assert.InRange(analyzer.ToneLevelDbfs(0), -30.05, -29.95);
        Assert.InRange(analyzer.MinToneLevelDbfs(0), -30.05, -29.95);
        Assert.InRange(analyzer.PeakDbfs, -30.01, -29.99);
        Assert.InRange(analyzer.RmsDbfs, -33.1, -32.9);
        Assert.Equal(5 * 48000, analyzer.FramesAnalyzed);
    }

    [Fact]
    public void AGapOfSilenceIsOneGlitch()
    {
        var analyzer = new ToneAnalyzer([1000]);
        var signal = Tone(1000, 0.0316f, 48000);
        Array.Clear(signal, 2 * 20000, 2 * 480);

        analyzer.Process(signal);

        Assert.Equal(1, analyzer.Glitches);
        Assert.Equal(20000, analyzer.FirstGlitchFrame);
        Assert.Equal(20000, analyzer.LastGlitchFrame);
    }

    [Fact]
    public void ASkippedBlockIsAGlitch()
    {
        var analyzer = new ToneAnalyzer([440]);
        var signal = Tone(440, 0.0316f, 48000);

        analyzer.Process(signal.AsSpan(0, 2 * 20000));
        analyzer.Process(signal.AsSpan(2 * 20100));

        Assert.Equal(1, analyzer.Glitches);
    }

    [Fact]
    public void TwoTonesAreCheckedTogetherAndMeasuredApart()
    {
        var analyzer = new ToneAnalyzer([1000, 440]);
        var signal = Tone(1000, 0.0316f, 48000);
        var second = Tone(440, 0.01f, 48000);
        for (var i = 0; i < signal.Length; i++)
        {
            signal[i] += second[i];
        }

        analyzer.Process(signal);
        Assert.Equal(0, analyzer.Glitches);
        Assert.InRange(analyzer.ToneLevelDbfs(0), -30.1, -29.9);
        Assert.InRange(analyzer.ToneLevelDbfs(1), -40.1, -39.9);

        Array.Clear(signal, 2 * 30000, 2 * 100);
        analyzer.Process(signal);
        Assert.Equal(1, analyzer.Glitches);
    }

    [Fact]
    public void FadesOfTheEnginesLengthAreNotGlitches()
    {
        var analyzer = new ToneAnalyzer([1000]);
        var signal = Tone(1000, 0.0316f, 48000);
        for (var frame = 0; frame < 240; frame++)
        {
            var gain = frame / 240f;
            signal[2 * (24000 + frame)] *= 1 - gain;
            signal[(2 * (24000 + frame)) + 1] *= 1 - gain;
        }

        Array.Clear(signal, 2 * 24240, 2 * 4800);
        for (var frame = 0; frame < 240; frame++)
        {
            var gain = frame / 240f;
            signal[2 * (29040 + frame)] *= gain;
            signal[(2 * (29040 + frame)) + 1] *= gain;
        }

        analyzer.Process(signal);

        Assert.Equal(0, analyzer.Glitches);
    }

    [Fact]
    public void ProcessingDoesNotAllocate()
    {
        var analyzer = new ToneAnalyzer([1000, 440]);
        var signal = Tone(1000, 0.0316f, 4800);

        Assert.Equal(0, TestAudio.AllocatedBytes(() => analyzer.Process(signal)));
    }

    [Fact]
    public void ALoopingToneIsAWholeNumberOfCycles()
    {
        var clip = ToneGenerator.CreateLoopingTone(440, -30, TimeSpan.FromSeconds(1));

        // 440 Hz repeats every 1200 samples (11 cycles) at 48 kHz.
        Assert.Equal(0, clip.FrameCount % 1200);
        Assert.Equal(48000, clip.FrameCount);
    }

    [Fact]
    public void APulseHasSoftEdgesAndSilenceAfterIt()
    {
        var clip = ToneGenerator.CreatePulse(1000, -30, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(1));
        var analyzer = new ToneAnalyzer([1000]);

        analyzer.Process(clip.ToArray());
        analyzer.Process(clip.ToArray());

        Assert.Equal(48000, clip.FrameCount);
        Assert.Equal(0f, clip.ToArray()[0]);
        Assert.Equal(0f, clip.ToArray()[2 * 30000]);
        Assert.Equal(0, analyzer.Glitches);
    }

    private static float[] Tone(double frequency, float amplitude, int frames)
    {
        var samples = new float[frames * 2];
        var phase = 0.0;
        ToneGenerator.FillSine(samples, frequency, amplitude, ref phase);
        return samples;
    }
}
