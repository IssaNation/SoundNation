using SoundNation.Audio.Mixing;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Playing a part of a clip with its fades, and the peaks that a picture of a clip is made of.
/// </summary>
public sealed class TrimTests
{
    private const int FadeIn = VoicePool.FadeInFrames;

    [Fact]
    public void OnlyThePartPlaysAndPositionsAreThoseOfThePart()
    {
        var voice = Begin(TestAudio.Ramp(5000), new(1000, 2000, 0, 0));

        var output = Mix(voice, 1000);
        Assert.Equal(1500f, TestAudio.Left(output, 500), 1);
        Assert.Equal(-1500f, TestAudio.Right(output, 500), 1);
        Assert.Equal(1000, voice.Position);

        output = Mix(voice, 1500);
        Assert.Equal(2000f, TestAudio.Left(output, 0), 1);
        Assert.InRange(TestAudio.Left(output, 999), 1f, 2999f * 1.05f / VoicePool.TailFadeFrames);
        Assert.Equal(0f, TestAudio.Left(output, 1000));
        Assert.True(voice.EndedByItself);
        Assert.Equal(2000, voice.Position);
    }

    [Fact]
    public void TheFadesAreStraightLinesAtTheEndsOfThePart()
    {
        var voice = Begin(TestAudio.Constant(10_000, 1f), new(500, 8000, 2000, 4000));

        var output = Mix(voice, 9000);

        Assert.Equal(0f, TestAudio.Left(output, 0));
        Assert.Equal(0.5f, TestAudio.Left(output, 1000), 4);
        Assert.Equal(1f, TestAudio.Left(output, 2000), 4);
        Assert.Equal(1f, TestAudio.Left(output, 4000), 4);
        Assert.Equal(0.5f, TestAudio.Left(output, 6000), 4);
        Assert.Equal(1f / 4000, TestAudio.Left(output, 7999), 6);
        Assert.Equal(0f, TestAudio.Left(output, 8000));
        Assert.True(voice.EndedByItself);
    }

    [Fact]
    public void ALoopGoesBackToTheStartOfThePartAndFadesEveryTime()
    {
        var voice = Begin(TestAudio.Ramp(5000), new(1000, 1000, 0, 0), loop: true);
        var output = Mix(voice, 2500);
        Assert.Equal(1999f, TestAudio.Left(output, 999), 1);
        Assert.Equal(1000f, TestAudio.Left(output, 1000), 1);
        Assert.Equal(1499f, TestAudio.Left(output, 2499), 1);
        Assert.Equal(500, voice.Position);

        voice = Begin(TestAudio.Constant(5000, 1f), new(1000, 1000, 400, 200), loop: true);
        output = Mix(voice, 3000);
        for (var round = 1000; round < 3000; round += 1000)
        {
            Assert.Equal(0f, TestAudio.Left(output, round));
            Assert.Equal(0.5f, TestAudio.Left(output, round + 200), 4);
            Assert.Equal(1f, TestAudio.Left(output, round + 600), 4);
            Assert.Equal(0.5f, TestAudio.Left(output, round + 900), 4);
        }
    }

    [Fact]
    public void ARestartGoesToTheStartOfThePart()
    {
        var voice = Begin(TestAudio.Ramp(5000), new(1000, 3000, 0, 0));
        Mix(voice, 2000);

        voice.Restart();
        var output = Mix(voice, 1000);

        var played = voice.Position;
        Assert.InRange(played, 1000 - FadeIn - 1, 1000 - FadeIn + 1);
        Assert.Equal(1000f + played - 1, TestAudio.Left(output, 999), 1);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("pause")]
    [InlineData("restart")]
    public void WhatHappensDuringAFadeMultipliesWithIt(string what)
    {
        var voice = Begin(TestAudio.Constant(20_000, 1f), new(0, 20_000, 10_000, 0));
        var before = TestAudio.Left(Mix(voice, 5000), 4999);
        Assert.Equal(0.5f, before, 3);

        if (what == "stop")
        {
            voice.Stop(VoicePool.FadeOutFrames);
        }
        else if (what == "pause")
        {
            voice.Pause();
        }
        else
        {
            voice.Restart();
        }

        var fade = what == "restart" ? FadeIn : VoicePool.FadeOutFrames;
        var output = Mix(voice, fade + 10);

        Assert.InRange(TestAudio.Left(output, 0), 0.49f, 0.51f);
        Assert.Equal(0.5f * (4999 + (fade / 2)) / 10_000, TestAudio.Left(output, (fade / 2) - 1), 3);
        Assert.InRange(TestAudio.Left(output, fade + 5), 0f, 0.001f);
    }

    [Fact]
    public void AVeryShortPartPlaysAndEnds()
    {
        var voice = Begin(TestAudio.Constant(30, 1f), new(10, 10, 5, 5));
        var output = Mix(voice, 100);

        Assert.True(TestAudio.Peak(output) > 0);
        Assert.Equal(0f, TestAudio.Left(output, 10));
        Assert.True(voice.EndedByItself);
    }

    [Theory]
    [InlineData(0.01, 0.02, 0, 0, 480, 480, 0, 0)]
    [InlineData(0.05, null, 0.01, 0.02, 2400, 2400, 480, 960)]

    // Shortened in proportion.
    [InlineData(0, 0.03, 0.03, 0.06, 0, 1440, 480, 960)]

    // Nothing of it, or less than a frame, is in this clip.
    [InlineData(3, 4.0, 0, 0, 0, 4800, 0, 0)]
    [InlineData(0.05, 0.050001, 0, 0, 0, 4800, 0, 0)]
    [InlineData(double.NaN, double.NaN, double.NaN, double.PositiveInfinity, 0, 4800, 0, 0)]
    [InlineData(0, 1e300, 1e300, 0, 0, 4800, 4800, 0)]
    public void ATrimBecomesWholeFramesInsideTheClip(
        double start, double? end, double fadeIn, double fadeOut, int first, int length, int fadeInFrames, int fadeOutFrames) =>
        Assert.Equal(
            new ClipPart(first, length, fadeInFrames, fadeOutFrames),
            ClipPart.Of(TestAudio.ConstantClip(4800, 1f), new() { Start = start, End = end, FadeIn = fadeIn, FadeOut = fadeOut }));

    [Fact]
    public async Task TheEngineReportsThePart()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var voice = bench.Engine.PlaySound(TestAudio.ConstantClip(48_000, 0.1f), new() { Trim = new() { Start = 0.5, End = 0.75 } }).Voice;
        bench.System.Render(Headphones).Pump(4800);

        var voices = new VoiceInfo[1];
        Assert.Equal(1, bench.Engine.GetVoices(voices));
        Assert.Equal((TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.25)), (voices[0].Position, voices[0].Duration));

        // The others' output is still at the start when the headphones have reached the end, and begins again with them.
        bench.System.Render(Headphones).Pump(48_000);
        bench.Engine.RestartSound(voice);
        bench.System.Render(Headphones).Pump(2400);
        Assert.Equal(1, bench.Engine.GetVoices(voices));
        Assert.Equal((TimeSpan.FromSeconds(0.05), TimeSpan.FromSeconds(0.25)), (voices[0].Position, voices[0].Duration));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100)]
    [InlineData(5000)]
    public void PeaksAreTheLowestAndHighestOfBothChannels(int columns)
    {
        var random = new Random(1);
        var samples = new float[2 * 1234];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (random.NextSingle() * 2) - 1;
        }

        var peaks = SoundClip.FromInterleavedStereo(samples).MeasurePeaks(columns, TestContext.Current.CancellationToken);

        Assert.Equal(columns, peaks.Length);
        for (var column = 0; column < columns; column++)
        {
            var start = column * 1234 / columns;
            var part = samples[(2 * start)..(2 * Math.Max(start + 1, (column + 1) * 1234 / columns))];
            Assert.Equal(new(part.Min(), part.Max()), peaks[column]);
        }
    }

    [Fact]
    public void PeaksOfNothingAreSilentAndMeasuringCanBeStopped()
    {
        Assert.Equal([default, default], SoundClip.FromInterleavedStereo([]).MeasurePeaks(2, TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => TestAudio.ConstantClip(100, 1f).MeasurePeaks(2, new(canceled: true)));
    }

    private static Voice Begin(float[] samples, ClipPart part, bool loop = false)
    {
        var voice = new Voice();
        voice.Begin(SoundClip.FromInterleavedStereo(samples), 1f, loop, part);
        return voice;
    }

    private static float[] Mix(Voice voice, int frames)
    {
        var output = new float[2 * frames];
        if (voice.IsActive)
        {
            voice.MixInto(output);
        }

        return output;
    }
}
