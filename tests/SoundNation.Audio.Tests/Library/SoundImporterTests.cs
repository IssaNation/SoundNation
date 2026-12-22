using System.Diagnostics;
using SoundNation.Audio.Import;
using SoundNation.Audio.Library;
using SoundNation.Audio.Tests.Import;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.Audio.Tests.Library;

public sealed class SoundImporterTests : LibraryTestBase
{
    [Fact]
    public async Task EveryFileGetsItsOwnResultAndOneBadFileDoesNotStopTheOthers()
    {
        Decoder.Failures["broken"] = SoundDecodeFailure.Damaged;
        Decoder.Failures["text"] = SoundDecodeFailure.NotAudio;
        Decoder.Failures["endless"] = SoundDecodeFailure.TooLong;
        var locked = Source("locked");
        await using var holder = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        string[] files =
        [
            Source("first"),
            Source("broken"),
            Source("text"),
            Source("endless"),
            Source("notes", extension: ".txt"),
            Source("huge", content: "huge " + new string('0', 2000)),
            locked,
            Path.Combine(MediaFolder, "nowhere.mp3"),
            Source("last"),
        ];
        var board = Library.AddBoard("Main");
        var reports = new List<SoundImportProgress>();

        var report = await Importer(maxFileBytes: 1000).ImportAsync(files, board.Id, asFavorites: true, new Recorder(reports), Cancellation);

        Assert.Equal(
            [
                SoundImportOutcome.Added,
                SoundImportOutcome.Damaged,
                SoundImportOutcome.Unsupported,
                SoundImportOutcome.TooLong,
                SoundImportOutcome.Unsupported,
                SoundImportOutcome.TooLarge,
                SoundImportOutcome.FileError,
                SoundImportOutcome.Missing,
                SoundImportOutcome.Added,
            ],
            report.Results.Select(result => result.Outcome));
        Assert.Equal(files, report.Results.Select(result => result.Path));
        Assert.All(report.Results, result => Assert.Equal(result.Outcome == SoundImportOutcome.Added, result.Message is null));
        Assert.Contains("Another program", report.Results[6].Message, StringComparison.Ordinal);
        Assert.Equal(Enumerable.Range(1, files.Length), reports.Select(progress => progress.Completed));

        // Only the good files are left, on the board in order, measured and ready to play.
        Assert.Equal(["first", "last"], Library.Snapshot.Sounds.Select(sound => sound.Name));
        Assert.Equal(Library.Snapshot.Sounds.Select(sound => sound.Id), Library.Snapshot.Boards[0].Items.Select(item => item.Sound));
        Assert.All(Library.Snapshot.Sounds, sound => Assert.True(sound.IsFavorite));
        Assert.All(Library.Snapshot.Sounds, sound => Assert.Equal(1000, sound.Analysis?.FrameCount));
        Assert.All(Library.Snapshot.Sounds, sound => Assert.True(Cache.TryGet(sound.Id, out _)));
        Assert.Equal(2, Cache.GetStatistics().LoadedSounds);
        Assert.Equal(2, Directory.GetFiles(MediaFolder).Length);
        Assert.Single(Decoder.Started, name => name == "first");
    }

    [Fact]
    public async Task ContentTheLibraryHasIsNotAddedTwice()
    {
        var existing = await AddAsync("horn");
        var board = Library.AddBoard("Main");
        string[] files = [Source("copy", content: "horn 1000"), Source("new"), Source("same", content: "new 1000")];

        var report = await Importer().ImportAsync(files, board.Id, cancellationToken: Cancellation);

        Assert.Equal(
            [SoundImportOutcome.AlreadyInLibrary, SoundImportOutcome.Added, SoundImportOutcome.AlreadyInLibrary],
            report.Results.Select(result => result.Outcome));
        Assert.Equal(existing.Id, report.Results[0].Sound);
        Assert.Equal(report.Results[1].Sound, report.Results[2].Sound);
        Assert.Equal(2, Library.Snapshot.Sounds.Length);
        Assert.Equal(2, Library.Snapshot.Boards[0].Items.Length);
    }

    [Theory]
    [InlineData(null)] // missing
    [InlineData("horn 9999")] // damaged
    public async Task ContentUnderAnotherExtensionRestoresTheSound(string? damaged)
    {
        var horn = await AddAsync("horn");
        await Cache.LoadNowAsync(horn.Id, Cancellation);
        File.Delete(MediaPath(horn));
        if (damaged is not null)
        {
            await File.WriteAllTextAsync(MediaPath(horn), damaged, Cancellation);
            Library.SetMediaState(horn.Media!, MediaState.Damaged);
        }

        var report = await Importer().ImportAsync([Source("horn", extension: ".mp4")], cancellationToken: Cancellation);

        Assert.Equal(SoundImportOutcome.AlreadyInLibrary, Assert.Single(report.Results).Outcome);
        Assert.Equal(MediaState.Available, Library.GetMediaState(horn.Id));
        Assert.Equal("horn 1000", await File.ReadAllTextAsync(MediaPath(horn), Cancellation));
        Assert.Single(Directory.GetFiles(MediaFolder));
    }

    [Fact]
    public async Task FoldersAreSearchedWithinLimitsAndLinksAreNotFollowed()
    {
        var sounds = Path.GetDirectoryName(Source("b", folder: "sounds"))!;
        Source("a", folder: "sounds");
        Source("c", folder: @"sounds\sub");
        Source("notes", folder: "sounds", extension: ".txt");
        File.SetAttributes(Source("hidden", folder: "sounds"), FileAttributes.Hidden);
        Source("deepest", folder: "sounds" + string.Concat(Enumerable.Repeat(@"\d", 16)));
        Source("tooDeep", folder: "sounds" + string.Concat(Enumerable.Repeat(@"\d", 17)));
        var links = new[] { Path.Combine(sounds, "link"), Path.Combine(sounds, "loop") };
        await MakeJunctionAsync(links[0], Path.GetDirectoryName(Source("linked", folder: "elsewhere"))!);
        await MakeJunctionAsync(links[1], sounds);

        var report = await Importer().ImportAsync([sounds, Path.Combine(sounds, "a.mp3")], cancellationToken: Cancellation);
        var limited = await Importer(maxFiles: 2).ImportAsync([sounds], cancellationToken: Cancellation);

        // Deleting the test's folder would fail at the links.
        Array.ForEach(links, Directory.Delete);
        Assert.False(report.HasMoreFiles);
        Assert.All(report.Results, result => Assert.Equal(SoundImportOutcome.Added, result.Outcome));
        Assert.Equal(["a", "b", "deepest", "c"], report.Results.Select(result => Path.GetFileNameWithoutExtension(result.Path)));

        Assert.True(limited.HasMoreFiles);
        Assert.Equal(2, limited.Results.Count);
    }

    [Fact]
    public async Task CancellingKeepsWhatWasAddedAndLeavesNothingElse()
    {
        Decoder.Hold("b", "c");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var import = Importer().ImportAsync([Source("a"), Source("b"), Source("c"), Source("d")], cancellationToken: cancel.Token);
        await Decoder.WaitForStartsAsync(3);

        await cancel.CancelAsync();
        var report = await import;

        Assert.Equal(
            [SoundImportOutcome.Added, SoundImportOutcome.Cancelled, SoundImportOutcome.Cancelled, SoundImportOutcome.Cancelled],
            report.Results.Select(result => result.Outcome));
        Assert.Equal("a", Assert.Single(Library.Snapshot.Sounds).Name);
        Assert.Single(Directory.GetFiles(MediaFolder));
        Assert.Equal(1, Cache.GetStatistics().LoadedSounds);

        // The decoders were told to stop too.
        Assert.True(await EndsAsync(() => Decoder.Threads.All(thread => !thread.IsAlive)));
    }

    [Fact]
    public async Task AHungFileIsReportedAndTheImportGoesOn()
    {
        Decoder.Hangs = true;
        Decoder.Hold("hung");
        var import = Importer().ImportAsync([Source("hung"), Source("a"), Source("b"), Source("c")], cancellationToken: Cancellation);
        await Decoder.WaitForStartsAsync(2);

        // The clock moves for every file, so the second one, prepared beside the first, has to be done by then.
        Assert.True(await EndsAsync(() => Cache.GetStatistics().LoadedSounds == 1));
        Clock.Advance(SoundCache.TimeLimit);
        var report = await import;

        Assert.Equal(SoundImportOutcome.TimedOut, report.Results[0].Outcome);
        Assert.All(report.Results.Skip(1), result => Assert.Equal(SoundImportOutcome.Added, result.Outcome));
        Assert.Equal(3, Library.Snapshot.Sounds.Length);
    }

    [Fact]
    public async Task ImportingDropsNoSoundFromAFullCache()
    {
        UseCache(budgetBytes: 1500 * FrameBytes);
        var loaded = await AddAsync("loaded", analysis: ControlledDecoder.Analysis(1000));
        await Cache.PreloadAsync([loaded.Id]);

        var report = await Importer().ImportAsync([Source("new")], cancellationToken: Cancellation);

        Assert.Equal(SoundImportOutcome.Added, Assert.Single(report.Results).Outcome);
        Assert.True(Cache.TryGet(loaded.Id, out _));
        Assert.False(Cache.TryGet(report.Results[0].Sound!.Value, out _));
    }

    [Fact]
    public async Task AReadOnlyLibraryIsRefused()
    {
        await using var second = await SoundLibrary.OpenAsync(Path.GetDirectoryName(MediaFolder)!, cancellationToken: Cancellation);
        using var cache = new SoundCache(second, 1 << 20);

        await Assert.ThrowsAsync<LibraryReadOnlyException>(
            () => new SoundImporter(second, cache).ImportAsync([Source("a")], cancellationToken: Cancellation));
    }

    // ---- With the real decoders ----

    [Fact]
    public async Task OurOwnFormatsAreImportedAndLoadedAgainLater()
    {
        var wav = Source("tone", extension: ".wav");
        await File.WriteAllBytesAsync(wav, WavFile.FromFloats(TestAudio.Constant(4800, 0.25f)), Cancellation);
        string[] files = [Corpus("vorbis-44k.ogg"), Corpus("opus-stereo.opus"), wav];

        await CheckRealImportAsync(files, files.Length);
    }

    [Fact]
    [Trait("Category", "MediaFoundation")]
    public async Task TheWholeCorpusIsImportedAndLoadedAgainLater()
    {
        foreach (var codec in new[] { "MP3", "AAC", "ALAC", "FLAC" })
        {
            CorpusFiles.NeedWindowsCodec(codec);
        }

        var supported = Directory.GetFiles(Path.Combine(CorpusFiles.Folder, "Supported")).Length;
        var report = await CheckRealImportAsync([CorpusFiles.Folder], supported);

        // AIFF is not looked for in folders; the other two are refused.
        Assert.Equal(2, report.Results.Count(result => result.Outcome == SoundImportOutcome.Unsupported));
        Assert.Equal(supported + 2, report.Results.Count);
    }

    private static string Corpus(string name) => Path.Combine(CorpusFiles.Folder, "Supported", name);

    private static async Task MakeJunctionAsync(string link, string target)
    {
        // Unlike a symbolic link, a junction needs no special rights.
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true })!;
        await process.WaitForExitAsync(Cancellation);
        Assert.Equal(0, process.ExitCode);
    }

    private async Task<SoundImportReport> CheckRealImportAsync(string[] paths, int added)
    {
        var budget = new SoundSettings().EffectiveMemoryBudgetBytes;
        Cache.Dispose();
        SoundImportReport report;
        using (var cache = new SoundCache(Library, budget))
        {
            report = await new SoundImporter(Library, cache).ImportAsync(paths, cancellationToken: Cancellation);
            Assert.Equal(added, report.Results.Count(result => result.Outcome == SoundImportOutcome.Added));
            Assert.Equal(added, Library.Snapshot.Sounds.Length);
            Assert.All(Library.Snapshot.Sounds, sound => Assert.True(cache.TryGet(sound.Id, out _)));
        }

        // As at the next start: nothing in memory, the lengths known.
        using var later = new SoundCache(Library, budget);
        var results = await later.PreloadAsync(Library.Snapshot.Sounds.Select(sound => sound.Id));
        Assert.All(results, result => Assert.Equal((SoundLoadOutcome.Loaded, null), (result.Outcome, result.Message)));
        Assert.Equal(Library.Snapshot.Sounds.Select(sound => sound.Analysis!.FrameCount), results.Select(result => (long)result.Clip!.FrameCount));
        return report;
    }

    private SoundImporter Importer(int maxFiles = 5000, long maxFileBytes = 1 << 20) =>
        new(Library, Cache) { MaxFiles = maxFiles, MaxFileBytes = maxFileBytes };

    private sealed class Recorder(List<SoundImportProgress> reports) : IProgress<SoundImportProgress>
    {
        public void Report(SoundImportProgress value) => reports.Add(value);
    }
}
