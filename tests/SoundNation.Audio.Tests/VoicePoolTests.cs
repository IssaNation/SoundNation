using SoundNation.Audio.Mixing;

namespace SoundNation.Audio.Tests;

public sealed class VoicePoolTests
{
    private static readonly int FadeIn = VoicePool.FadeInFrames;
    private static readonly int FadeOut = VoicePool.FadeOutFrames;

    [Fact]
    public void AVoiceFadesInThenPlaysTheClipTimesItsGain()
    {
        var pool = new VoicePool();
        pool.Start(new VoiceId(1), TestAudio.ConstantClip(2000, 0.5f), 0.5f, false);
        var output = new float[2 * 1000];

        pool.MixInto(output);

        Assert.Equal(0.25f / FadeIn, TestAudio.Left(output, 0), 6);
        Assert.True(TestAudio.Left(output, FadeIn / 2) < 0.25f);
        Assert.Equal(0.25f, TestAudio.Left(output, FadeIn - 1), 6);
        Assert.Equal(0.25f, TestAudio.Left(output, 999), 6);
        Assert.Equal(0.25f, TestAudio.Right(output, 999), 6);
    }

    [Fact]
    public void TheFadeInRisesSteadilyWithoutAJump()
    {
        var pool = new VoicePool();
        pool.Start(new VoiceId(1), TestAudio.ConstantClip(1000, 1f), 1f, false);
        var output = new float[2 * FadeIn];

        pool.MixInto(output);

        for (var frame = 1; frame < FadeIn; frame++)
        {
            var step = TestAudio.Left(output, frame) - TestAudio.Left(output, frame - 1);
            Assert.InRange(step, 0.9f / FadeIn, 1.1f / FadeIn);
        }
    }

    [Fact]
    public void AClipEndsByItselfAndFreesItsVoice()
    {
        var pool = new VoicePool();
        pool.Start(new VoiceId(1), TestAudio.ConstantClip(500, 1f), 1f, false);
        var output = new float[2 * 1000];

        pool.MixInto(output);

        Assert.Equal(1f, TestAudio.Left(output, 499));
        Assert.Equal(0f, TestAudio.Left(output, 500));
        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void ALoopingVoiceWrapsWithoutAGap()
    {
        var pool = new VoicePool();
        var clip = SoundClip.FromInterleavedStereo(TestAudio.Ramp(300));
        pool.Start(new VoiceId(1), clip, 1f, true);
        var output = new float[2 * 1000];

        pool.MixInto(output);

        Assert.Equal(299f, TestAudio.Left(output, 299));
        Assert.Equal(0f, TestAudio.Left(output, 300));
        Assert.Equal(1f, TestAudio.Left(output, 301));
        Assert.Equal(99f, TestAudio.Left(output, 999));
        Assert.Equal(1, pool.ActiveCount);
    }

    [Fact]
    public void StoppingFadesOutOverTenMillisecondsThenFreesTheVoice()
    {
        var pool = new VoicePool();
        pool.Start(new VoiceId(7), TestAudio.ConstantClip(48000, 1f), 1f, false);
        var output = new float[2 * 1000];
        pool.MixInto(output);

        pool.Stop(new VoiceId(7));
        Array.Clear(output);
        pool.MixInto(output);

        Assert.Equal(1f - (1f / FadeOut), TestAudio.Left(output, 0), 5);
        Assert.True(TestAudio.Left(output, FadeOut / 2) is > 0.4f and < 0.6f);
        Assert.Equal(0f, TestAudio.Left(output, FadeOut));
        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void StoppingDuringTheFadeInFadesOutFromWhereItIs()
    {
        var pool = new VoicePool();
        pool.Start(new VoiceId(1), TestAudio.ConstantClip(48000, 1f), 1f, false);
        var output = new float[2 * (FadeIn / 2)];
        pool.MixInto(output);
        var reached = TestAudio.Left(output, (FadeIn / 2) - 1);

        pool.Stop(new VoiceId(1));
        output = new float[2 * (FadeOut + 2)];
        pool.MixInto(output);

        Assert.True(TestAudio.Left(output, 0) < reached);
        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void ManyVoicesOverlapAndAddUp()
    {
        var pool = new VoicePool();
        for (var i = 1; i <= 40; i++)
        {
            Assert.True(pool.Start(new VoiceId(i), TestAudio.ConstantClip(2000, 0.01f), 1f, false));
        }

        var output = new float[2 * 1000];
        pool.MixInto(output);

        Assert.Equal(40, pool.ActiveCount);
        Assert.Equal(0.4f, TestAudio.Left(output, 999), 5);
    }

    [Fact]
    public void StopOneLeavesTheOthersPlaying()
    {
        var pool = new VoicePool();
        pool.Start(new VoiceId(1), TestAudio.ConstantClip(48000, 0.1f), 1f, false);
        pool.Start(new VoiceId(2), TestAudio.ConstantClip(48000, 0.2f), 1f, false);
        var output = new float[2 * 1000];
        pool.MixInto(output);

        pool.Stop(new VoiceId(1));
        pool.Stop(new VoiceId(99));
        Array.Clear(output);
        pool.MixInto(output);

        Assert.Equal(1, pool.ActiveCount);
        Assert.Equal(0.2f, TestAudio.Left(output, 999), 5);
    }

    [Fact]
    public void StopAllFadesEveryVoice()
    {
        var pool = new VoicePool();
        for (var i = 1; i <= 5; i++)
        {
            pool.Start(new VoiceId(i), TestAudio.ConstantClip(48000, 0.1f), 1f, true);
        }

        pool.StopAll();
        var output = new float[2 * FadeOut];
        pool.MixInto(output);

        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void AFullPoolRejectsAndCountsNewSounds()
    {
        var pool = new VoicePool(capacity: 2);

        Assert.True(pool.Start(new VoiceId(1), TestAudio.ConstantClip(100, 0.1f), 1f, false));
        Assert.True(pool.Start(new VoiceId(2), TestAudio.ConstantClip(100, 0.1f), 1f, false));
        Assert.False(pool.Start(new VoiceId(3), TestAudio.ConstantClip(100, 0.1f), 1f, false));

        Assert.Equal(1, pool.Rejected);
    }

    [Fact]
    public void AFinishedVoiceIsReused()
    {
        var pool = new VoicePool(capacity: 1);
        pool.Start(new VoiceId(1), TestAudio.ConstantClip(10, 0.1f), 1f, false);
        pool.MixInto(new float[2 * 20]);

        Assert.True(pool.Start(new VoiceId(2), TestAudio.ConstantClip(10, 0.1f), 1f, false));
    }

    [Fact]
    public void MixingDoesNotAllocate()
    {
        var pool = new VoicePool();
        var clip = TestAudio.ConstantClip(48000, 0.1f);
        for (var i = 1; i <= 16; i++)
        {
            pool.Start(new VoiceId(i), clip, 1f, true);
        }

        var output = new float[2 * 480];

        Assert.Equal(0, TestAudio.AllocatedBytes(() => pool.MixInto(output)));
    }
}
