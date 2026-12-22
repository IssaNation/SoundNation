using System.Runtime.CompilerServices;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Playing sounds through the engine: the limit of 32, where they play, and how their end is reported.
/// </summary>
public sealed class SoundPlaybackTests
{
    private static readonly SoundClip Long = TestAudio.ConstantClip(480_000, 0.01f);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task ASoundThatEndsIsReportedOnceWithItsTag()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var result = bench.Engine.PlaySound(TestAudio.ConstantClip(1000, 0.1f), new PlayOptions { Tag = 42 });
        Assert.Equal((AudioOutputs.Both, PlayRefusal.None), (result.PlayingOn, result.Refusal));

        // It ends on the headphones first; it is over when it has ended on both.
        bench.System.Render(Headphones).Pump(2000);
        await bench.AdvanceAsync(Moment);
        Assert.Empty(bench.Events);
        bench.System.Render(CableInput).Pump(2000);
        await bench.AdvanceAsync(Moment);

        Assert.Equal(new EngineEvent(EngineEventKind.VoiceEnded, result.Voice, 42, VoiceEndReason.Finished), Assert.Single(bench.Events));
        Assert.Equal(0, bench.Engine.ActiveVoiceCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASoundThatWasOverBeforeTheStopIsReportedAsFinished(bool engineStops)
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var voice = bench.Engine.PlaySound(TestAudio.ConstantClip(100, 0.1f)).Voice;
        await bench.SettleAsync();

        // It ends here, and is not collected before the stop.
        bench.Tick();
        if (engineStops)
        {
            await bench.Engine.StopAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            bench.Engine.StopSound(voice);
        }

        await bench.AdvanceAsync(Moment);

        Assert.Equal(VoiceEndReason.Finished, Assert.Single(bench.Events).Reason);
    }

    [Fact]
    public async Task ASendOfZeroKeepsASoundOffThatOutput()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();

        var preview = bench.Engine.PlaySound(Long, new PlayOptions { MeSend = 0.5f, OthersSend = 0f, Gain = 0.5f });
        var heard = bench.Run(5);

        Assert.Equal(AudioOutputs.Me, preview.PlayingOn);
        Assert.Equal(0f, TestAudio.Peak(heard));
        Assert.Equal(0.0025f, bench.System.Render(Headphones).Pump()[^1], 5);
        Assert.Equal(PlayRefusal.EmptyClip, bench.Engine.PlaySound(SoundClip.FromInterleavedStereo([])).Refusal);
    }

    [Fact]
    public async Task TheThirtyThirdSoundReplacesTheOldest()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var voices = Enumerable.Range(0, 32).Select(_ => bench.Engine.PlaySound(Long).Voice).ToList();
        bench.Tick();

        var extra = bench.Engine.PlaySound(Long);
        bench.Run(3);
        await bench.AdvanceAsync(Moment);

        Assert.Equal(PlayRefusal.None, extra.Refusal);
        Assert.Equal((voices[0], VoiceEndReason.Replaced), (Assert.Single(bench.Events).Voice, bench.Events[0].Reason));
        Assert.Equal(32, bench.Engine.ActiveVoiceCount);
    }

    [Fact]
    public async Task ABurstBeyondThePlacesForFadingSoundsIsRefusedAndNoRequestIsLost()
    {
        // No audio is rendered meanwhile, as between two requests of a device.
        await using var bench = new EngineBench();
        await bench.StartAsync();

        var results = Enumerable.Range(0, 60).Select(_ => bench.Engine.PlaySound(Long)).ToList();

        Assert.Equal(48, results.Count(result => result.Refusal == PlayRefusal.None));
        Assert.All(results.Skip(48), result => Assert.Equal(PlayRefusal.VoiceLimit, result.Refusal));

        // Tens of thousands of changes in the same moment crowd out nothing: every sound still stops.
        for (var i = 0; i < 2000; i++)
        {
            foreach (var result in results.Take(48))
            {
                bench.Engine.SetSoundGain(result.Voice, i / 2000f);
            }
        }

        bench.Engine.StopAllSounds();
        bench.Run(3);
        await bench.AdvanceAsync(Moment);

        Assert.Equal(0, bench.Engine.ActiveVoiceCount);
        Assert.Equal(48, bench.Events.Count);
        Assert.Equal(48, bench.Events.Select(raised => raised.Voice).Distinct().Count());
        Assert.Equal(16, bench.Events.Count(raised => raised.Reason == VoiceEndReason.Replaced));
        Assert.Equal(PlayRefusal.None, bench.Engine.PlaySound(Long).Refusal);
    }

    [Fact]
    public async Task ASoundOnALostOutputAloneEndsWithIt()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var onMe = bench.Engine.PlaySound(Long, new PlayOptions { OthersSend = 0f }).Voice;
        var onBoth = bench.Engine.PlaySound(Long).Voice;
        bench.Tick();

        bench.HeadphonesDevice.IsActive = false;
        bench.System.Render(Headphones).Lose();
        await bench.SettleAsync();

        Assert.Equal(new EngineEvent(EngineEventKind.VoiceEnded, onMe, 0, VoiceEndReason.OutputLost), Assert.Single(bench.Events));
        var voices = new VoiceInfo[8];
        Assert.Equal(1, bench.Engine.GetVoices(voices));
        Assert.Equal(onBoth, voices[0].Voice);
    }

    [Fact]
    public async Task PauseResumeRestartAndStopShowInTheList()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var voice = bench.Engine.PlaySound(Long, new PlayOptions { Tag = 7 }).Voice;
        bench.Run(10);
        var info = Single(bench);
        Assert.Equal((VoicePlayState.Playing, 7L, TimeSpan.FromMilliseconds(100)), (info.State, info.Tag, info.Position));
        Assert.Equal(TimeSpan.FromSeconds(10), info.Duration);

        bench.Engine.PauseSound(voice);
        bench.Run(2);
        var held = Single(bench);
        Assert.Equal(VoicePlayState.Paused, held.State);
        Assert.Equal(0f, TestAudio.Peak(bench.Run(20)));
        Assert.Equal(held.Position, Single(bench).Position);

        bench.Engine.ResumeSound(voice);
        Assert.Equal(0.01f, bench.Run(2)[^1], 4);
        Assert.True(Single(bench).Position > held.Position);

        bench.Engine.RestartSound(voice);
        bench.Run(2);
        Assert.InRange(Single(bench).Position, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20));

        bench.Engine.StopSound(voice, TimeSpan.FromMilliseconds(100));
        bench.Run(5);
        Assert.Equal(VoicePlayState.Ending, Single(bench).State);
        bench.Run(6);
        await bench.AdvanceAsync(Moment);
        Assert.Equal(VoiceEndReason.Stopped, Assert.Single(bench.Events).Reason);
    }

    [Fact]
    public async Task ARestartAfterOneOutputReachedTheEndPlaysOnBothAgain()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var voice = bench.Engine.PlaySound(TestAudio.ConstantClip(1000, 0.1f)).Voice;
        bench.System.Render(Headphones).Pump(1500);

        bench.Engine.RestartSound(voice);
        var heardByMe = bench.System.Render(Headphones).Pump(1500);
        var heardByOthers = bench.System.Render(CableInput).Pump(1500);
        await bench.AdvanceAsync(Moment);

        Assert.Equal(0.1f, TestAudio.Left(heardByMe, 500), 3);
        Assert.Equal(0.1f, TestAudio.Left(heardByOthers, 700), 3);
        Assert.Equal(VoiceEndReason.Finished, Assert.Single(bench.Events).Reason);
    }

    [Fact]
    public async Task AClipIsLetGoWhenItsSoundHasEnded()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var clip = PlayAndForget(bench);
        bench.Run(5);
        await bench.AdvanceAsync(Moment);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(clip.IsAlive);
    }

    [Fact]
    public async Task ASoundKeepsItsSamplesWhileItPlays()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        var clip = PlayAndForget(bench, frames: 20_000);
        var heard = bench.System.Render(Headphones).Pump(2000);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        // Memory that was freed by mistake would be given out again here, and be heard.
        var others = Enumerable.Range(0, 50).Select(_ => TestAudio.ConstantClip(20_000, 0.7f)).ToList();
        heard = bench.System.Render(Headphones).Pump(2000);

        Assert.True(clip.IsAlive);
        Assert.All(Enumerable.Range(0, 2000), frame => Assert.Equal(0.1f, TestAudio.Left(heard, frame), 3));
        GC.KeepAlive(others);
    }

    [Fact]
    public async Task ReadingTheStateAllocatesNothing()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Engine.PlaySound(Long);
        var voices = new VoiceInfo[48];

        Assert.Equal(0, TestAudio.AllocatedBytes(() =>
        {
            bench.Engine.GetVoices(voices);
            _ = bench.Engine.GetStatistics();
        }));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PlayAndForget(EngineBench bench, int frames = 1000)
    {
        var clip = TestAudio.ConstantClip(frames, 0.1f);
        bench.Engine.PlaySound(clip);
        return new WeakReference(clip);
    }

    private static VoiceInfo Single(EngineBench bench)
    {
        var voices = new VoiceInfo[2];
        Assert.Equal(1, bench.Engine.GetVoices(voices));
        return voices[0];
    }
}
