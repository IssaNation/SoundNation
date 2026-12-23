using SoundNation.Audio.Import;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.Audio.Tests.Library;

public sealed class SoundCacheTests : LibraryTestBase
{
    [Fact]
    public async Task AnAddedSoundIsLoadedInTheBackgroundAndCanBePlayed()
    {
        var sound = await AddAsync("horn", 1000);

        var result = Assert.Single(await Cache.PreloadAsync([sound.Id]));

        Assert.Equal(SoundLoadOutcome.Loaded, result.Outcome);
        Assert.True(Cache.TryGet(sound.Id, out var clip));
        Assert.Equal(1000, clip.FrameCount);

        // The library had it loaded already, and it can be played a moment before that load counts as done.
        Assert.True(SpinWait.SpinUntil(() => Cache.GetStatistics().WaitingSounds == 0, TimeSpan.FromSeconds(30)));
        var statistics = Cache.GetStatistics();
        Assert.Equal((1, 1000L * FrameBytes, 0), (statistics.LoadedSounds, statistics.LoadedBytes, statistics.WaitingSounds));
        Assert.Equal(["horn"], Decoder.Started);
        Assert.False(Cache.TryGet(SoundId.New(), out _));
        Assert.Equal(SoundLoadOutcome.UnknownSound, (await Cache.LoadNowAsync(SoundId.New(), Cancellation)).Outcome);
    }

    [Fact]
    public async Task ASoundToPlayNowGoesBeforeTheOthers()
    {
        Decoder.Hold("a", "b");
        await AddAsync("a");
        await AddAsync("b");
        await Decoder.WaitForStartsAsync(2);
        await AddAsync("c");
        await AddAsync("d");
        var wanted = await AddAsync("wanted");

        var load = Cache.LoadNowAsync(wanted.Id, Cancellation);
        Decoder.Release("a");

        Assert.Equal(SoundLoadOutcome.Loaded, (await load).Outcome);
        Assert.Equal("wanted", Decoder.Started.ElementAt(2));
        Assert.Equal(2, Decoder.MostAtOnce);
    }

    [Fact]
    public async Task SoundsThatAreNextGoBeforeThoseThatWaitButStillStopAtTheBudget()
    {
        UseCache(budgetBytes: 4500 * FrameBytes);
        Decoder.Hold("a", "b");
        var sounds = new List<SoundId>();
        foreach (var name in new[] { "a", "b", "c", "d", "e", "f" })
        {
            sounds.Add((await AddAsync(name, analysis: ControlledDecoder.Analysis(1000))).Id);
        }

        await Decoder.WaitForStartsAsync(2);
        var next = Cache.PreloadAsync([sounds[4], sounds[5]], isNext: true);
        var all = Cache.PreloadAsync(sounds);
        Decoder.Release("a");
        await next;
        Decoder.Release("b");

        Assert.Equal(
            [SoundLoadOutcome.Loaded, SoundLoadOutcome.Loaded, SoundLoadOutcome.NoRoom, SoundLoadOutcome.NoRoom, SoundLoadOutcome.Loaded, SoundLoadOutcome.Loaded],
            (await all).Select(result => result.Outcome));
        Assert.Equal(["e", "f"], Decoder.Started.Skip(2));
        Assert.Equal(SoundLoadOutcome.NoRoom, Assert.Single(await Cache.PreloadAsync([sounds[2]], isNext: true)).Outcome);
    }

    [Fact]
    public async Task SoundsThatShareAFileAndCallersThatWantItAtOnceShareOneDecoding()
    {
        Decoder.Hold("horn");
        var first = await AddAsync("horn");
        var second = await AddAsync("copy", content: "horn 1000");

        var loads = new[] { first, second, first }.Select(sound => Cache.LoadNowAsync(sound.Id, Cancellation)).ToList();
        Decoder.Release("horn");
        var results = await Task.WhenAll(loads);

        Assert.NotNull(results[0].Clip);
        Assert.All(results, result => Assert.Same(results[0].Clip, result.Clip));
        Assert.Single(Decoder.Started);
        Assert.Equal(1, Cache.GetStatistics().LoadedSounds);
    }

    [Fact]
    public async Task LoadingAheadStopsAtTheBudgetAndCountsWhatIsBeingDecoded()
    {
        UseCache(budgetBytes: 2500 * FrameBytes);
        Decoder.Hold("a", "b");
        var a = await AddAsync("a", analysis: ControlledDecoder.Analysis(1000));
        var b = await AddAsync("b", analysis: ControlledDecoder.Analysis(1000));
        await Decoder.WaitForStartsAsync(2);
        var all = Cache.PreloadAsync([a.Id, b.Id, (await AddAsync("c", analysis: ControlledDecoder.Analysis(1000))).Id]);

        Decoder.Release("a");
        Decoder.Release("b");

        Assert.Equal([SoundLoadOutcome.Loaded, SoundLoadOutcome.Loaded, SoundLoadOutcome.NoRoom], (await all).Select(result => result.Outcome));
        Assert.Equal(["a", "b"], Decoder.Started.Order());
    }

    [Fact]
    public async Task ASoundToPlayNowReplacesTheOnesNotPlayedForLongest()
    {
        UseCache(budgetBytes: 3000 * FrameBytes);
        var sounds = new List<Sound>();
        foreach (var name in new[] { "a", "b", "c" })
        {
            sounds.Add(await AddAsync(name, analysis: ControlledDecoder.Analysis(1000)));
            await Cache.PreloadAsync([sounds[^1].Id]);
        }

        // c was never played, so it goes first. Then b, which was played before a.
        Assert.True(Cache.TryGet(sounds[1].Id, out _));
        Assert.True(Cache.TryGet(sounds[0].Id, out _));
        var d = await AddAsync("d", analysis: ControlledDecoder.Analysis(1000));
        await Cache.LoadNowAsync(d.Id, Cancellation);
        var kept = await Cache.PreloadAsync(sounds.Select(sound => sound.Id));
        Assert.Equal([SoundLoadOutcome.Loaded, SoundLoadOutcome.Loaded, SoundLoadOutcome.NoRoom], kept.Select(result => result.Outcome));

        // Its length is not known, so room for all of it is made only once it is decoded.
        var e = await AddAsync("e", 2000);
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(e.Id, Cancellation)).Outcome);
        Assert.Equal(3000L * FrameBytes, Cache.GetStatistics().LoadedBytes);
        Assert.True(Cache.TryGet(d.Id, out _));

        Cache.MemoryBudgetBytes = 2000 * FrameBytes;
        Assert.Equal(1000L * FrameBytes, Cache.GetStatistics().LoadedBytes);
        Assert.True(Cache.TryGet(d.Id, out _));
    }

    [Fact]
    public async Task ASoundLargerThanTheBudgetCanStillBePlayed()
    {
        UseCache(budgetBytes: 100);
        var sound = await AddAsync("long", 5000);

        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(sound.Id, Cancellation)).Outcome);
        Assert.True(Cache.TryGet(sound.Id, out _));
    }

    [Fact]
    public async Task MissingAndOutdatedMeasurementsAreStoredAndCurrentOnesAreNotMadeAgain()
    {
        // Too long to keep, which is known only once it is decoded. The measurements are kept anyway.
        UseCache(budgetBytes: 1500 * FrameBytes);
        var unmeasured = await AddAsync("unmeasured", 2000);
        Assert.Equal(SoundLoadOutcome.NoRoom, Assert.Single(await Cache.PreloadAsync([unmeasured.Id])).Outcome);
        var outdated = await AddAsync("outdated", 700, new() { Version = SoundAnalysis.CurrentVersion - 1, FrameCount = 5 });
        await Cache.PreloadAsync([outdated.Id]);
        var current = await AddAsync("current", 300, ControlledDecoder.Analysis(300));
        await Cache.PreloadAsync([current.Id]);

        Assert.Equal([2000, 700, 300], Library.Snapshot.Sounds.Select(sound => (int)sound.Analysis!.FrameCount));
        Assert.All(Library.Snapshot.Sounds, sound => Assert.True(sound.Analysis!.IsCurrent));
        Assert.Equal((true, null), (Decoder.Options["outdated"]!.Measure, Decoder.Options["outdated"]!.ExpectedFrames));
        Assert.Equal((false, 300L), (Decoder.Options["current"]!.Measure, Decoder.Options["current"]!.ExpectedFrames));
    }

    [Fact]
    public async Task ChangedAndMissingFilesNeverReachTheDecoderAndTheLibraryIsTold()
    {
        // No room, so that nothing is loaded before the files are changed.
        UseCache(budgetBytes: 0);
        var changed = await AddAsync("horn");
        var missing = await AddAsync("drum");
        await Cache.PreloadAsync([changed.Id, missing.Id]);
        await File.WriteAllTextAsync(MediaPath(changed), "hor! 1000", Cancellation);
        File.Delete(MediaPath(missing));

        var results = new[] { await Cache.LoadNowAsync(changed.Id, Cancellation), await Cache.LoadNowAsync(missing.Id, Cancellation) };

        Assert.Equal([SoundLoadOutcome.Damaged, SoundLoadOutcome.Missing], results.Select(result => result.Outcome));
        Assert.All(results, result => Assert.NotNull(result.Message));
        Assert.Equal([MediaState.Damaged, MediaState.Missing], Library.Snapshot.Sounds.Select(sound => Library.GetMediaState(sound.Id)));
        Assert.Equal([SoundLoadOutcome.Damaged, SoundLoadOutcome.Missing], (await Cache.PreloadAsync([changed.Id, missing.Id])).Select(result => result.Outcome));
        Assert.Empty(Decoder.Started);

        // Playing it again looks again, so a file that came back works without a restart.
        await File.WriteAllTextAsync(MediaPath(missing), "drum 1000", Cancellation);
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(missing.Id, Cancellation)).Outcome);
        Assert.Equal(MediaState.Available, Library.GetMediaState(missing.Id));
    }

    [Theory]
    [InlineData(SoundDecodeFailure.Damaged, SoundLoadOutcome.Damaged, MediaState.Damaged)]
    [InlineData(SoundDecodeFailure.DecoderUnavailable, SoundLoadOutcome.Unsupported, MediaState.Unsupported)]
    [InlineData(SoundDecodeFailure.TooLong, SoundLoadOutcome.TooLong, MediaState.Unsupported)]
    public async Task WhatTheDecoderFindsGoesIntoTheLibrary(SoundDecodeFailure failure, SoundLoadOutcome outcome, MediaState state)
    {
        Decoder.Failures["horn"] = failure;
        var sound = await AddAsync("horn");

        var result = await Cache.LoadNowAsync(sound.Id, Cancellation);

        Assert.Equal((outcome, "Failure of horn."), (result.Outcome, result.Message));
        Assert.Equal(state, Library.GetMediaState(sound.Id));
    }

    [Fact]
    public async Task RemovedSoundsAreDroppedAndRelinkedOnesLoaded()
    {
        var removed = await AddAsync("removed");
        var relinked = await AddAsync("old");
        await Cache.PreloadAsync([removed.Id, relinked.Id]);

        Library.RemoveSounds([removed.Id]);
        await Library.RelinkFromFileAsync(relinked.Id, Source("new", 400), acceptDifferentContent: true, Cancellation);

        // Nobody asked for it: the cache follows the library.
        Assert.True(await EndsAsync(() => Cache.TryGet(relinked.Id, out _)));
        Assert.True(Cache.TryGet(relinked.Id, out var clip));
        Assert.Equal(400, clip.FrameCount);
        Assert.Equal(400L * FrameBytes, Cache.GetStatistics().LoadedBytes);
    }

    [Fact]
    public async Task ASoundRelinkedToContentInMemoryIsMeasured()
    {
        var horn = await AddAsync("horn");
        var drum = await AddAsync("drum");
        await Cache.LoadNowAsync(horn.Id, Cancellation);
        await Cache.LoadNowAsync(drum.Id, Cancellation);

        await Library.RelinkFromFileAsync(drum.Id, Source("horn"), acceptDifferentContent: true, Cancellation);

        // Nothing is decoded again, so nothing else would measure it.
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(drum.Id, Cancellation)).Outcome);
        Assert.Equal(2, Decoder.Started.Count);
        Library.Snapshot.TryGetSound(drum.Id, out var relinked);
        Assert.NotNull(relinked!.Analysis);
    }

    [Fact]
    public async Task ASoundRemovedWhileItIsDecodedIsNotKept()
    {
        Decoder.Hold("horn");
        var sound = await AddAsync("horn");
        await Decoder.WaitForStartsAsync(1);
        var load = Cache.LoadNowAsync(sound.Id, Cancellation);

        Library.RemoveSounds([sound.Id]);
        Decoder.Release("horn");
        await load;

        Assert.Equal((0, 0L), (Cache.GetStatistics().LoadedSounds, Cache.GetStatistics().LoadedBytes));
    }

    [Fact]
    public async Task CancellingStopsTheWaitingAndNotTheLoading()
    {
        Decoder.Hold("horn");
        var sound = await AddAsync("horn");
        using var cancel = new CancellationTokenSource();
        var given = Cache.LoadNowAsync(sound.Id, cancel.Token);
        var other = Cache.LoadNowAsync(sound.Id, Cancellation);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given);
        Decoder.Release("horn");

        Assert.Equal(SoundLoadOutcome.Loaded, (await other).Outcome);
    }

    [Fact]
    public async Task TheThreadsAreInTheBackgroundAndEndWhenThereIsNothingToDo()
    {
        Decoder.Hold("horn");
        var sound = await AddAsync("horn");
        await Decoder.WaitForStartsAsync(1);
        var thread = Assert.Single(Decoder.Threads);
        Assert.True(thread.IsBackground);
        Assert.Equal(ThreadPriority.BelowNormal, thread.Priority);

        Decoder.Release("horn");
        await Cache.PreloadAsync([sound.Id]);

        Assert.True(await EndsAsync(() => !thread.IsAlive));
    }

    [Fact]
    public async Task AHungFileIsGivenUpAndTheOthersStillLoad()
    {
        Decoder.Hangs = true;
        Decoder.Hold("hung1", "hung2");
        var hung = await AddAsync("hung1");
        await AddAsync("hung2");
        await Decoder.WaitForStartsAsync(2);
        var load = Cache.LoadNowAsync(hung.Id, Cancellation);
        var fine = await AddAsync("fine");

        Clock.Advance(SoundCache.TimeLimit);

        Assert.Equal(SoundLoadOutcome.TimedOut, (await load).Outcome);
        Assert.Equal(MediaState.Damaged, Library.GetMediaState(hung.Id));
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(fine.Id, Cancellation)).Outcome);
        Assert.Equal(2, Cache.GetStatistics().StuckThreads);

        // It would only hang another thread, until the first one turns out not to be stuck for good.
        Assert.Equal(SoundLoadOutcome.TimedOut, (await Cache.LoadNowAsync(hung.Id, Cancellation)).Outcome);
        Assert.Equal(3, Decoder.Started.Count);
        Decoder.Release("hung1");
        Assert.True(await EndsAsync(() => Cache.GetStatistics().StuckThreads == 1));
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(hung.Id, Cancellation)).Outcome);
        Assert.Equal(MediaState.Available, Library.GetMediaState(hung.Id));
    }

    [Fact]
    public async Task WithTooManyHungFilesLoadingFailsAtOnceUntilOneEnds()
    {
        const int Most = SoundCache.MaxThreads + SoundCache.MaxStuckThreads;
        var names = Enumerable.Range(0, Most).Select(i => $"hung{i}").ToArray();
        Decoder.Hangs = true;
        Decoder.Hold(names);
        foreach (var name in names)
        {
            await AddAsync(name);
        }

        var fine = await AddAsync("fine");
        var waiting = Cache.PreloadAsync([fine.Id]);
        for (var i = 0; i < Most; i += SoundCache.MaxThreads)
        {
            await Decoder.WaitForStartsAsync(SoundCache.MaxThreads);
            Clock.Advance(SoundCache.TimeLimit);
        }

        Assert.Equal(SoundLoadOutcome.TimedOut, Assert.Single(await waiting).Outcome);
        Assert.Equal(SoundLoadOutcome.TimedOut, (await Cache.LoadNowAsync(fine.Id, Cancellation)).Outcome);
        Assert.Equal(Most, Cache.GetStatistics().StuckThreads);
        Assert.DoesNotContain("fine", Decoder.Started);

        Decoder.Release(names[0]);
        Assert.True(await EndsAsync(() => Cache.GetStatistics().StuckThreads < Most));
        Assert.Equal(SoundLoadOutcome.Loaded, (await Cache.LoadNowAsync(fine.Id, Cancellation)).Outcome);
    }

    [Fact]
    public async Task ClosingDoesNotWaitForAHungFile()
    {
        Decoder.Hangs = true;
        Decoder.Hold("hung");
        var hung = await AddAsync("hung");
        await Decoder.WaitForStartsAsync(1);
        var load = Cache.LoadNowAsync(hung.Id, Cancellation);

        Cache.Dispose();
        await Library.DisposeAsync();

        Assert.Equal(SoundLoadOutcome.Cancelled, (await load).Outcome);
        Assert.Equal(SoundLoadOutcome.Cancelled, (await Cache.LoadNowAsync(hung.Id, Cancellation)).Outcome);
        Assert.True(Decoder.Threads.Single().IsAlive);
    }
}
