using SoundNation.Audio.Mixing;

namespace SoundNation.Audio.Tests;

/// <summary>
/// One sound on one output: its fades, position, gain and end.
/// </summary>
public sealed class VoiceTests
{
    // The largest step between two samples that does not click: a full-scale fade over 5 ms.
    private const float Smooth = 1.05f / VoicePool.FadeInFrames;

    private const int FadeIn = VoicePool.FadeInFrames;
    private const int FadeOut = VoicePool.FadeOutFrames;

    [Fact]
    public void AVoiceFadesInThenPlaysTheClipTimesItsGain()
    {
        var voice = Begin(TestAudio.ConstantClip(2000, 0.5f), gain: 0.5f);

        var output = Mix(voice, 1000);

        Assert.Equal(0.25f / FadeIn, TestAudio.Left(output, 0), 6);
        Assert.True(TestAudio.Left(output, FadeIn / 2) < 0.25f);
        Assert.Equal(0.25f, TestAudio.Left(output, FadeIn), 5);
        Assert.Equal(0.25f, TestAudio.Right(output, 999), 5);
        AssertSmooth(output);
    }

    [Fact]
    public void AClipFadesOutOverItsLastTwoMillisecondsAndEnds()
    {
        var voice = Begin(TestAudio.ConstantClip(1000, 1f));

        var output = Mix(voice, 1500);

        Assert.Equal(1f, TestAudio.Left(output, 1000 - VoicePool.TailFadeFrames - 1), 5);
        Assert.InRange(TestAudio.Left(output, 999), 0.001f, 0.02f);
        Assert.Equal(0f, TestAudio.Left(output, 1000));
        Assert.True(voice.HasEnded);
        Assert.True(voice.EndedByItself);
    }

    [Fact]
    public void AVoiceHasEndedOnceItsLastFrameIsPlayedAlsoIfItIsStoppedThen()
    {
        var voice = new Voice();
        voice.Begin(TestAudio.ConstantClip(480, 0.5f), 1f, loop: false);
        voice.MixInto(new float[2 * 480]);

        Assert.True(voice.HasEnded);
        voice.Stop(VoicePool.FadeOutFrames);
        Assert.True(voice.EndedByItself);
        Assert.Equal(480, voice.Position);
    }

    [Fact]
    public void ALoopingVoiceWrapsWithoutAGapOrAFade()
    {
        var voice = Begin(SoundClip.FromInterleavedStereo(TestAudio.Ramp(300)), loop: true);

        var output = Mix(voice, 1000);

        Assert.Equal(299f, TestAudio.Left(output, 299), 3);
        Assert.Equal(0f, TestAudio.Left(output, 300));
        Assert.Equal(1f, TestAudio.Left(output, 301), 3);
        Assert.Equal(99f, TestAudio.Left(output, 999), 3);
        Assert.True(voice.IsActive);
    }

    [Fact]
    public void StoppingFadesOutOverTheGivenTimeThenEnds()
    {
        var voice = Begin(TestAudio.ConstantClip(48000, 1f));
        Mix(voice, 1000);

        voice.Stop(FadeOut);
        var output = Mix(voice, 1000);

        Assert.Equal(1f - (1f / FadeOut), TestAudio.Left(output, 0), 5);
        Assert.InRange(TestAudio.Left(output, FadeOut / 2), 0.4f, 0.6f);
        Assert.Equal(0f, TestAudio.Left(output, FadeOut + 1));
        Assert.True(voice.HasEnded);
        Assert.False(voice.EndedByItself);
    }

    [Fact]
    public void StoppingDuringTheFadeInFadesOutFromWhereItIs()
    {
        var voice = Begin(TestAudio.ConstantClip(48000, 1f));
        var reached = TestAudio.Left(Mix(voice, FadeIn / 2), (FadeIn / 2) - 1);

        voice.Stop(FadeOut);
        var output = Mix(voice, FadeOut);

        Assert.True(TestAudio.Left(output, 0) < reached);
        Assert.True(voice.HasEnded);
    }

    [Fact]
    public void PauseAndResumeKeepThePositionAndDoNotClick()
    {
        var voice = Begin(TestAudio.ConstantClip(48000, 1f));
        List<float> output = [.. Mix(voice, 1000)];

        voice.Pause();
        output.AddRange(Mix(voice, 1000));
        var position = voice.Position;
        output.AddRange(Mix(voice, 1000));
        Assert.Equal(position, voice.Position);
        Assert.Equal(0f, output[^1]);

        voice.Resume();
        output.AddRange(Mix(voice, 1000));

        Assert.Equal(1f, output[^1], 5);
        Assert.InRange(voice.Position, position + 999, position + 1001);
        AssertSmooth([.. output]);
    }

    [Fact]
    public void ARestartFadesOutAndPlaysFromTheStart()
    {
        // The second half of the clip is twice as loud as the first.
        float[] samples = [.. TestAudio.Constant(24000, 0.4f), .. TestAudio.Constant(24000, 0.8f)];
        var voice = Begin(SoundClip.FromInterleavedStereo(samples));
        Mix(voice, 30000);

        voice.Restart();
        var output = Mix(voice, (2 * FadeIn) + 10);

        Assert.InRange(TestAudio.Left(output, 0), 0.7f, 0.8f);
        Assert.Equal(0.4f, TestAudio.Left(output, (2 * FadeIn) + 5), 3);
        Assert.InRange(voice.Position, FadeIn, FadeIn + 20);
        AssertSmooth(output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(FadeIn - 1)]
    [InlineData(FadeIn)]
    public void ARestartJustBeforeTheEndWins(int framesLeft)
    {
        var voice = Begin(TestAudio.ConstantClip(1000, 1f));
        List<float> output = [.. Mix(voice, 1000 - framesLeft)];

        voice.Restart();
        output.AddRange(Mix(voice, 600));

        Assert.True(voice.IsActive);
        Assert.Equal(1f, output[^1], 5);
        Assert.InRange(voice.Position, 600 - FadeIn - 1, 600);

        // The fade of the restart and the one at the end of the clip add up.
        AssertSmooth([.. output], Smooth + (1.05f / VoicePool.TailFadeFrames));
        output.AddRange(Mix(voice, 1000));
        Assert.True(voice.HasEnded && voice.EndedByItself);
    }

    [Fact]
    public void AStopAfterARestartJustBeforeTheEndStillStops()
    {
        var voice = Begin(TestAudio.ConstantClip(1000, 1f));
        Mix(voice, 900);

        voice.Restart();
        Mix(voice, 10);
        voice.Stop(48000);
        Mix(voice, 200);

        Assert.True(voice.HasEnded);
    }

    [Fact]
    public void ARestartWhilePausedPlays()
    {
        var voice = Begin(TestAudio.ConstantClip(48000, 1f));
        Mix(voice, 5000);
        voice.Pause();
        Mix(voice, 5000);

        voice.Restart();
        var output = Mix(voice, 1000);

        Assert.Equal(1f, output[^1], 5);
        Assert.InRange(voice.Position, 990, 1000);
    }

    [Fact]
    public void ANewGainIsReachedWithoutAJump()
    {
        var voice = Begin(TestAudio.ConstantClip(48000, 0.5f));
        Mix(voice, 1000);

        voice.SetGain(2f);
        var output = Mix(voice, 1000);

        Assert.InRange(TestAudio.Left(output, 0), 0.5f, 0.51f);
        Assert.Equal(1f, TestAudio.Left(output, VoicePool.GainRampFrames), 4);
        AssertSmooth(output);
    }

    [Fact]
    public void AFreedSlotPlaysTheNextSoundFromTheStart()
    {
        var voice = Begin(TestAudio.ConstantClip(10, 0.1f));
        voice.SetGain(9f);
        voice.Restart();
        Mix(voice, 1000);
        Assert.True(voice.HasEnded);
        voice.Free();
        Assert.False(voice.HasEnded || voice.IsActive);

        voice.Begin(TestAudio.ConstantClip(5000, 0.2f), 1f, false);

        Assert.Equal(0.2f, Mix(voice, 1000)[^1], 5);
        Assert.Equal(1000, voice.Position);
    }

    [Fact]
    public void AFullPoolAddsUpAndNothingItDoesAllocates()
    {
        var pool = new VoicePool();
        for (var i = 0; i < VoicePool.Capacity; i++)
        {
            // Every other one plays a part with fades, which are not over the frame that is looked at.
            pool[i].Begin(TestAudio.ConstantClip(2000, 0.01f), 1f, loop: true, i % 2 == 0 ? null : new(100, 1500, 300, 300));
        }

        var output = new float[2 * 1000];
        pool.MixInto(output);
        Assert.Equal(VoicePool.Capacity, pool.CountActive());
        Assert.Equal(0.48f, TestAudio.Left(output, 999), 4);

        Assert.Equal(0, TestAudio.AllocatedBytes(() =>
        {
            pool[0].Pause();
            pool[1].Restart();
            pool[2].SetGain(0.5f);
            pool.MixInto(output);
            pool[0].Resume();
            pool.MixInto(output);
            pool[3].Stop(1);
            pool.MixInto(output);
        }));
    }

    private static Voice Begin(SoundClip clip, float gain = 1f, bool loop = false)
    {
        var voice = new Voice();
        voice.Begin(clip, gain, loop);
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

    private static void AssertSmooth(float[] output, float smooth = Smooth)
    {
        for (var frame = 1; frame < output.Length / 2; frame++)
        {
            var step = Math.Abs(TestAudio.Left(output, frame) - TestAudio.Left(output, frame - 1));
            Assert.True(step <= smooth, $"A jump of {step} at frame {frame}.");
        }
    }
}
