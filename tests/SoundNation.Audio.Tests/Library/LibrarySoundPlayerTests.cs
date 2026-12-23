using SoundNation.Audio.Import;
using SoundNation.Audio.Library;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests.Library;

public sealed class LibrarySoundPlayerTests : LibraryTestBase
{
    private const int LongFrames = 48_000;
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task ALoadedSoundPlaysAtItsGainOnTheChosenOutputs()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await LoadAsync("horn");
        Library.SetSoundVolume(sound.Id, -6);

        // Measured at -12 LUFS for a target of -18, and 6 dB down by its own volume.
        var result = player.Play(sound.Id, AudioOutputs.Others);
        Assert.Equal((SoundPlayOutcome.Started, AudioOutputs.Others), (result.Outcome, result.PlayingOn));
        Assert.Equal(0.5 * Math.Pow(10, -12 / 20.0), bench.Run(5)[^1], 4);
        Assert.Equal(0f, bench.System.Render(Headphones).Pump()[^1]);
        player.Stop(sound.Id);
        bench.Run(5);

        // The sound's own choice goes before the settings.
        player.Settings = new() { TargetLufs = -24 };
        player.Play(sound.Id, level: 0.5f);
        Assert.Equal(0.25 * Math.Pow(10, -18 / 20.0), bench.Run(5)[^1], 4);
        player.Stop(sound.Id);
        bench.Run(5);
        Library.SetSoundNormalize(sound.Id, false);
        player.Play(sound.Id);
        Assert.Equal(0.5 * Math.Pow(10, -6 / 20.0), bench.Run(5)[^1], 4);
    }

    [Fact]
    public async Task ASoundThatIsLoadedSoonEnoughStartsByItself()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await AddHeldAsync("horn");

        var result = player.Play(sound.Id, AudioOutputs.Me, loop: true);
        Assert.Equal(SoundPlayOutcome.Loading, result.Outcome);
        Assert.Empty(player.GetVoices(sound.Id));
        Clock.Advance(LibrarySoundPlayer.StartLimit);
        Decoder.Release("horn");
        var started = await result.Later!;

        Assert.Equal((SoundPlayOutcome.Started, AudioOutputs.Me), (started.Outcome, started.PlayingOn));
        bench.Run((LongFrames / Block) + 10);
        Assert.Equal(started.Voice, Assert.Single(player.GetVoices(sound.Id)).Voice);
    }

    [Fact]
    public async Task EachVoiceIsKnownByTheNumberItWasAskedForWith()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await AddHeldAsync("horn");
        var result = player.Play(sound.Id, loop: true, start: 7);
        Decoder.Release("horn");
        var first = (await result.Later!).Voice;
        Assert.Equal(7, player.GetStart(first));
        Assert.Equal(0, player.GetStart(player.Play(sound.Id).Voice));

        // Also after many that have ended.
        for (var start = 8; start < 8 + (2 * VoicePool.Capacity); start++)
        {
            var next = player.Play(sound.Id, start: start).Voice;
            Assert.Equal((start, 7), (player.GetStart(next), player.GetStart(first)));
            bench.Engine.StopSound(next);
            bench.Run(10);
        }
    }

    [Fact]
    public async Task ASoundThatTakesTooLongStaysSilentUntilTheNextTime()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await AddHeldAsync("horn");

        var result = player.Play(sound.Id);
        Clock.Advance(LibrarySoundPlayer.StartLimit + TimeSpan.FromMilliseconds(1));
        Decoder.Release("horn");

        Assert.Equal(SoundPlayOutcome.LoadedTooLate, (await result.Later!).Outcome);
        Assert.Equal(0, bench.Engine.ActiveVoiceCount);
        Assert.Equal(SoundPlayOutcome.Started, player.Play(sound.Id).Outcome);
    }

    [Fact]
    public async Task OnlyTheLastRequestForASoundThatLoadsCounts()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await AddHeldAsync("horn");

        var first = player.Play(sound.Id);
        var second = player.Play(sound.Id, AudioOutputs.Me);
        Decoder.Release("horn");

        Assert.Equal(SoundPlayOutcome.Cancelled, (await first.Later!).Outcome);
        Assert.Equal(AudioOutputs.Me, (await second.Later!).PlayingOn);
        Assert.Equal(1, bench.Engine.ActiveVoiceCount);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("stop all")]
    [InlineData("remove")]
    [InlineData("dispose")]
    public async Task NothingStartsAfterTheSoundWasStoppedWhileItLoaded(string how)
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await AddHeldAsync("horn");
        var result = player.Play(sound.Id);

        switch (how)
        {
            case "stop":
                player.Stop(sound.Id);
                break;
            case "stop all":
                player.StopAll();
                break;
            case "remove":
                Library.RemoveSounds([sound.Id]);
                break;
            default:
                player.Dispose();
                break;
        }

        Decoder.Release("horn");
        Assert.Equal(SoundPlayOutcome.Cancelled, (await result.Later!).Outcome);
        Assert.Equal(0, bench.Engine.ActiveVoiceCount);
    }

    [Fact]
    public async Task WhatCannotPlaySaysWhy()
    {
        await using var bench = new EngineBench();
        using var player = CreatePlayer(bench);
        var loaded = await LoadAsync("horn");
        Decoder.Failures["bad"] = SoundDecodeFailure.Damaged;
        Decoder.Hold("bad");
        var bad = await AddAsync("bad");

        Assert.Equal(PlayRefusal.EngineStopped, player.Play(loaded.Id).Refusal);
        var unknown = player.Play(SoundId.New());
        Assert.Equal((SoundPlayOutcome.NotLoaded, SoundLoadOutcome.UnknownSound), (unknown.Outcome, unknown.LoadOutcome));

        // However late it is known, a failure is reported as one.
        var result = player.Play(bad.Id);
        Clock.Advance(LibrarySoundPlayer.StartLimit * 2);
        Decoder.Release("bad");
        var failed = await result.Later!;
        Assert.Equal((SoundPlayOutcome.NotLoaded, SoundLoadOutcome.Damaged), (failed.Outcome, failed.LoadOutcome));
        Assert.Equal("Failure of bad.", failed.Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Play(loaded.Id, level: float.NaN));
    }

    [Fact]
    public async Task VoicesAndEventsNameTheirSoundAndASoundsVoicesStopTogether()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var horn = await LoadAsync("horn");
        var bell = await LoadAsync("bell");
        var other = bench.Engine.PlaySound(TestAudio.ConstantClip(LongFrames, 0.1f)).Voice;
        var horns = new[] { player.Play(horn.Id).Voice, player.Play(horn.Id).Voice };
        var bells = player.Play(bell.Id).Voice;
        bench.Tick();
        Assert.Equal(horns.Order(Comparer<VoiceId>.Create((a, b) => a.Value.CompareTo(b.Value))), player.GetVoices(horn.Id).Select(voice => voice.Voice));

        // Paused ones too.
        bench.Engine.PauseSound(horns[0]);
        bench.Run(3);
        player.Stop(horn.Id);
        bench.Run(3);
        await bench.AdvanceAsync(Moment);

        Assert.Equal(horns, bench.Events.Select(raised => raised.Voice).OrderBy(voice => voice.Value));
        Assert.All(bench.Events, raised => Assert.True(player.TryGetSound(raised.Tag, out var id) && id == horn.Id));
        Assert.Equal(bells, Assert.Single(player.GetVoices(bell.Id)).Voice);
        Assert.False(player.TryGetSound(0, out _));
        Assert.False(player.TryGetSound(3, out _));

        // Removing a sound stops it, and nothing else.
        Library.RemoveSounds([bell.Id]);
        bench.Run(3);
        await bench.AdvanceAsync(Moment);
        Assert.Equal((bells, VoiceEndReason.Stopped), (bench.Events[^1].Voice, bench.Events[^1].Reason));
        Assert.Equal(1, bench.Engine.ActiveVoiceCount);
        Assert.NotEqual(VoiceId.None, other);
        Assert.Equal(SoundLoadOutcome.UnknownSound, player.Play(bell.Id).LoadOutcome);
    }

    [Theory]
    [InlineData(SoundStops.None, true, true)]
    [InlineData(SoundStops.Itself, false, true)]
    [InlineData(SoundStops.Others, true, false)]
    [InlineData(SoundStops.All, false, false)]
    public async Task AStartStopsWhatItIsAskedTo(SoundStops stops, bool hornGoesOn, bool bellGoesOn)
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var horn = await LoadAsync("horn");
        var bell = await LoadAsync("bell");
        var before = player.Play(horn.Id).Voice;
        var other = player.Play(bell.Id).Voice;
        bench.Engine.PauseSound(other);

        var started = player.Play(horn.Id, stops: stops).Voice;
        bench.Run(3);
        await bench.AdvanceAsync(Moment);

        VoiceId[] expected = [.. hornGoesOn ? [before] : Array.Empty<VoiceId>(), .. bellGoesOn ? [other] : Array.Empty<VoiceId>(), started];
        Assert.Equal(expected, player.GetVoices(horn.Id).Concat(player.GetVoices(bell.Id)).Select(voice => voice.Voice).OrderBy(voice => voice.Value));
    }

    [Fact]
    public async Task ASoundThatIsStillLoadedDoesNotStartAfterOneThatStopsOthers()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var slow = await AddHeldAsync("slow");
        var horn = await LoadAsync("horn");
        var bell = await LoadAsync("bell");

        var first = player.Play(slow.Id);
        player.Play(horn.Id, stops: SoundStops.Others);
        var second = player.Play(slow.Id);
        player.Play(bell.Id);
        player.StopOthers(horn.Id);
        Decoder.Release("slow");

        Assert.Equal(SoundPlayOutcome.Cancelled, (await first.Later!).Outcome);
        Assert.Equal(SoundPlayOutcome.Cancelled, (await second.Later!).Outcome);
        bench.Run(3);
        await bench.AdvanceAsync(Moment);
        Assert.Empty(player.GetVoices(bell.Id));
        Assert.Single(player.GetVoices(horn.Id));
    }

    [Fact]
    public async Task ASoundThatIsRefusedLeavesTheOthersToLoad()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var slow = await AddHeldAsync("slow");
        var horn = await LoadAsync("horn");

        var loading = player.Play(slow.Id);
        Assert.Equal(PlayRefusal.NoOutput, player.Play(horn.Id, AudioOutputs.None, stops: SoundStops.All).Refusal);
        Decoder.Release("slow");

        Assert.Equal(SoundPlayOutcome.Started, (await loading.Later!).Outcome);
    }

    [Fact]
    public async Task ARequestThatIsTakenBackSaysSoBeforeItsFileIsRead()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var slow = await AddHeldAsync("slow");
        var loading = player.Play(slow.Id);

        player.StopAll();

        Assert.Equal(SoundPlayOutcome.Cancelled, (await loading.Later!.WaitAsync(TimeSpan.FromSeconds(20), Cancellation)).Outcome);
        Decoder.Release("slow");
    }

    [Fact]
    public async Task NothingStopsForASoundThatDoesNotStart()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var horn = await LoadAsync("horn");
        player.Play(horn.Id);

        Assert.Equal(SoundLoadOutcome.UnknownSound, player.Play(SoundId.New(), stops: SoundStops.All).LoadOutcome);
        bench.Run(3);

        Assert.Equal(VoicePlayState.Playing, Assert.Single(player.GetVoices(horn.Id)).State);
    }

    [Fact]
    public async Task AVolumeCanBeTriedBeforeItIsSaved()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await LoadAsync("horn");

        player.Preview(sound.Id, sound with { VolumeDb = -6, Normalize = false });

        Assert.Equal(0f, bench.Run(5)[^1]);
        Assert.Equal(0.5 * Math.Pow(10, -6 / 20.0), bench.System.Render(Headphones).Pump()[^1], 4);
    }

    [Fact]
    public async Task ASoundPlaysItsPartAndAnotherOneCanBeTried()
    {
        await using var bench = await StartBenchAsync();
        using var player = CreatePlayer(bench);
        var sound = await LoadAsync("horn");
        var whole = TimeSpan.FromSeconds((double)LongFrames / AudioEngineFormat.SampleRate);
        Library.SetSoundTrim(sound.Id, new() { Start = 0.1, End = 0.2 });

        player.Play(sound.Id);
        player.Preview(sound.Id, sound with { Trim = new() { Start = 0.05, End = 0.1 } });
        player.Preview(sound.Id);

        // The trim of a sound that plays already does not change.
        Library.SetSoundTrim(sound.Id, null);
        player.Play(sound.Id);

        Assert.Equal(
            [TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.05), TimeSpan.FromSeconds(0.1), whole],
            player.GetVoices(sound.Id).Select(voice => voice.Duration));
    }

    private static async Task<EngineBench> StartBenchAsync()
    {
        var bench = new EngineBench();
        await bench.StartAsync();
        return bench;
    }

    private LibrarySoundPlayer CreatePlayer(EngineBench bench) => new(Library, Cache, bench.Engine, new SoundSettings(), Clock);

    // Added, but its decoding does not end before the test lets it.
    private async Task<Sound> AddHeldAsync(string name)
    {
        Decoder.Hold(name);
        return await AddAsync(name, LongFrames);
    }

    private async Task<Sound> LoadAsync(string name)
    {
        var sound = await AddAsync(name, LongFrames);
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(sound.Id, Cancellation)).Outcome);
        return sound;
    }
}
