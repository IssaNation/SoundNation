using System.Collections.Immutable;
using System.Text;
using SoundNation.Core.Library;
using SoundNation.Core.Packs;
using static SoundNation.Core.Tests.Packs.SoundPackTests;

namespace SoundNation.Core.Tests.Packs;

/// <summary>
/// Importing a pack adds everything or nothing, whatever goes wrong and whenever.
/// </summary>
public sealed class PackImportTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly List<string> _decoded = [];
    private readonly byte[] _picture = Png(4, 4);
    private readonly byte[] _redrawn = Png(5, 5);

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task APackBecomesANewBoardWithNewSounds()
    {
        await using var library = await OpenLibraryAsync();
        var own = await AddAsync(library, "horn");
        var ownBoard = library.AddBoard("Horns");
        var changes = new List<LibraryChange>();
        library.Changed += (_, change) => changes.Add(change);
        var progress = new List<int>();

        using var pack = await OpenPackAsync();
        var board = await PackImport.ImportAsync(library, pack, DecodeAsync, RedrawAsync, new ListProgress(progress), _cancellationToken);

        Assert.Equal((2, "Horns"), (library.Snapshot.Boards.Length, board.Name));
        Assert.Equal(library.Snapshot.Boards[1], board);
        Assert.NotEqual(ownBoard.Id, board.Id);
        var sounds = board.Items.Select(item => library.Snapshot.TryGetSound(item.Sound, out var sound) ? sound : null!).ToList();
        Assert.Equal(["First", "Second", "Again"], sounds.Select(sound => sound.Name));
        Assert.Equal(4, library.Snapshot.Sounds.Select(sound => sound.Id).Append(own.Id).Distinct().Count());
        Assert.Equal((-3d, 7), (sounds[1].VolumeDb, sounds[1].Analysis!.FrameCount));
        Assert.NotNull(sounds[0].AddedUtc);
        Assert.All(sounds, sound => Assert.Equal(MediaState.Available, library.GetMediaState(sound.Id)));

        // The sound the library had is another one, and is as it was.
        Assert.Equal(own, library.Snapshot.Sounds[0]);

        // The picture is the one that was drawn again.
        Assert.Equal(_redrawn, await library.Images.ReadAsync(sounds[0].Image!, _cancellationToken));
        Assert.Equal([Hash(_redrawn) + ".png"], Files("Images"));
        Assert.Equal([.. new[] { Hash("horn"), Hash("quack") }.Select(hash => hash + ".mp3").Order(StringComparer.Ordinal)], Files("Media"));

        // One change, and each file once.
        var change = Assert.Single(changes);
        Assert.Equal(LibraryChangeKind.SoundsAdded, change.Kind);
        Assert.Equal(board.Items.Select(item => item.Sound), change.Sounds);
        Assert.Equal([board.Id], change.Boards);
        Assert.Equal([Hash("horn"), Hash("quack")], _decoded);
        Assert.Equal([1, 2, 3], progress);
        Assert.Equal(3, PackImport.CountFiles(pack));
    }

    [Fact]
    public async Task WhatWasImportedIsStillThereAfterTheNextOpen()
    {
        await using (var library = await OpenLibraryAsync())
        {
            using var pack = await OpenPackAsync();
            await PackImport.ImportAsync(library, pack, DecodeAsync, RedrawAsync, cancellationToken: _cancellationToken);
        }

        await using var reopened = await OpenLibraryAsync();

        Assert.Equal((0, 0), (reopened.OpenReport.Repairs, reopened.OpenReport.DeletedMediaFiles));
        Assert.Equal(3, reopened.Snapshot.Sounds.Length);
        Assert.Equal((2, 1), (Files("Media").Length, Files("Images").Length));
    }

    [Theory]
    [InlineData("wrong content")]
    [InlineData("too short")]
    [InlineData("too long")]
    [InlineData("decoder refuses")]
    [InlineData("decoder fails")]
    [InlineData("nothing measured")]
    [InlineData("too much sound")]
    [InlineData("wrong picture")]
    [InlineData("picture cannot be drawn")]
    [InlineData("drawn picture is none")]
    [InlineData("library full")]
    [InlineData("cancelled at the start")]
    [InlineData("cancelled at the first sound")]
    [InlineData("cancelled at the last sound")]
    [InlineData("cancelled at the picture")]
    [InlineData("cancelled at the end")]
    public async Task AnImportThatFailsOrIsCancelledChangesNothing(string how)
    {
        await using var library = await OpenLibraryAsync();

        // The library has the first sound already, so its file has to stay.
        await AddAsync(library, "horn");
        await library.FlushAsync(_cancellationToken);
        var before = library.Snapshot;
        var files = Files();
        var json = await File.ReadAllTextAsync(Path.Combine(_directory.Path, "Library", SoundLibrary.DocumentFileName), _cancellationToken);
        library.MaxDocumentBytes = how == "library full" ? json.Length : library.MaxDocumentBytes;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
        var quack = how switch
        {
            "wrong content" => "QUACK",
            "too short" => "quac",
            "too long" => "quack!",
            _ => "quack",
        };
        using var pack = await OpenPackAsync(
            quack,
            how == "wrong picture" ? Png(6, 6) : null,
            how == "too much sound" ? new() { MaxDuration = TimeSpan.FromSeconds(1) } : null);
        CancelIf("cancelled at the start");

        var importing = PackImport.ImportAsync(library, pack, Decode, Redraw, new ListProgress([], count => CancelIf(count == 3 ? "cancelled at the end" : "")), cancellation.Token);

        if (how.StartsWith("cancelled", StringComparison.Ordinal))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importing);
        }
        else if (how is "decoder fails")
        {
            await Assert.ThrowsAsync<IOException>(() => importing);
        }
        else if (how is "drawn picture is none")
        {
            await Assert.ThrowsAsync<ArgumentException>(() => importing);
        }
        else
        {
            var exception = await Assert.ThrowsAsync<PackException>(() => importing);
            Assert.Equal(
                how switch
                {
                    "decoder refuses" or "nothing measured" => PackProblem.UnusableSound,
                    "too much sound" => PackProblem.TooLong,
                    "library full" => PackProblem.LibraryFull,
                    _ => PackProblem.Damaged,
                },
                exception.Problem);
            Assert.Equal(how is "decoder refuses" or "nothing measured" ? "Second" : null, exception.SoundName);
        }

        Assert.Same(before, library.Snapshot);
        Assert.Equal(LibrarySaveStatus.Saved, library.SaveStatus);
        Assert.Equal(files, Files());
        Assert.Equal(json, await File.ReadAllTextAsync(Path.Combine(_directory.Path, "Library", SoundLibrary.DocumentFileName), _cancellationToken));

        void CancelIf(string now)
        {
            if (how == now)
            {
                cancellation.Cancel();
            }
        }

        async Task<SoundAnalysis> Decode(SoundMedia media, CancellationToken cancellationToken)
        {
            var isLast = media.Sha256 == Hash("quack");
            CancelIf(isLast ? "cancelled at the last sound" : "cancelled at the first sound");
            cancellationToken.ThrowIfCancellationRequested();
            return (isLast, how) switch
            {
                (true, "decoder refuses") => throw new PackException(PackProblem.UnusableSound, "test") { Reason = "No." },
                (true, "decoder fails") => throw new IOException("test"),
                (true, "nothing measured") => new() { FrameCount = 0 },
                (_, "too much sound") => new() { FrameCount = 30_000, AudibleEndFrame = 1 },
                _ => await DecodeAsync(media, cancellationToken),
            };
        }

        Task<byte[]> Redraw(byte[] png, CancellationToken cancellationToken)
        {
            CancelIf("cancelled at the picture");
            cancellationToken.ThrowIfCancellationRequested();
            return how switch
            {
                "picture cannot be drawn" => throw new PackException(PackProblem.Damaged, "test"),
                "drawn picture is none" => Task.FromResult<byte[]>([1, 2, 3]),
                _ => RedrawAsync(png, cancellationToken),
            };
        }
    }

    [Fact]
    public async Task ALibraryThatCannotBeChangedTakesNoPack()
    {
        await using var library = await OpenLibraryAsync();
        await using var second = await OpenLibraryAsync();
        using var pack = await OpenPackAsync();

        await Assert.ThrowsAsync<LibraryReadOnlyException>(() => PackImport.ImportAsync(second, pack, DecodeAsync, RedrawAsync, cancellationToken: _cancellationToken));

        Assert.Empty(Files());
    }

    [Fact]
    public async Task WhatAnInterruptedImportLeftIsDeletedAtTheNextOpen()
    {
        await using (var library = await OpenLibraryAsync())
        {
            await AddAsync(library, "horn");
        }

        // As after the process was killed in the middle: a stored sound, a picture and half a file.
        await File.WriteAllTextAsync(Path.Combine(_directory.Path, "Library", "Media", Hash("quack") + ".mp3"), "quack", _cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_directory.Path, "Library", "Media", ".import-0123.tmp"), "qua", _cancellationToken);
        Directory.CreateDirectory(Path.Combine(_directory.Path, "Library", "Images"));
        await File.WriteAllBytesAsync(Path.Combine(_directory.Path, "Library", "Images", Hash(_picture) + ".png"), _picture, _cancellationToken);

        await using var reopened = await OpenLibraryAsync();

        Assert.Equal([Hash("horn") + ".mp3"], Files());
    }

    // ---- Export ----

    [Fact]
    public async Task AnExportedPackCanBeImportedAgain()
    {
        await using var library = await OpenLibraryAsync();
        var horn = await AddAsync(library, "horn");
        var quack = await AddAsync(library, "quack");
        using (var image = await library.Images.StoreAsync(_picture, _cancellationToken))
        {
            library.SetSoundLook(horn.Id, "red", "🎺", image.Image);
        }

        library.SetSoundPlay(horn.Id, new() { Mode = PlayMode.Hold, Audience = SoundAudience.Me });
        library.SetSoundTrim(horn.Id, new() { Start = 1, FadeOut = 2 });
        library.SetSoundTrim(quack.Id, new() { FadeIn = 1 });
        library.SetSoundVolume(horn.Id, -7);
        library.SetSoundNormalize(horn.Id, false);

        var export = await PackExport.PrepareAsync(library, [quack.Id, horn.Id, quack.Id, SoundId.New()]);
        Assert.Equal((3, 0, 9L, 1, null), (export.Sounds.Length, export.LeftOut.Length, export.TotalBytes, export.TrimmedSounds, export.Problem));
        await export.WriteAsync(PackPath, new() { Name = "Mine", Author = "", License = "CC0", Description = null }, cancellationToken: _cancellationToken);

        using var pack = await SoundPack.OpenAsync(PackPath, _cancellationToken);
        Assert.Equal(("Mine", null, "CC0", null), (pack.Name, pack.Author, pack.License, pack.Description));
        var board = await PackImport.ImportAsync(library, pack, DecodeAsync, (png, _) => Task.FromResult(png), cancellationToken: _cancellationToken);

        var copies = board.Items.Select(item => library.Snapshot.TryGetSound(item.Sound, out var sound) ? sound : null!).ToList();
        var original = library.Snapshot.Sounds[0];
        Assert.Equal(["quack", "horn", "quack"], copies.Select(sound => sound.Name));
        Assert.Equal(
            original with
            {
                Id = copies[1].Id,
                AddedUtc = copies[1].AddedUtc,
                Analysis = copies[1].Analysis,
                Media = original.Media! with { OriginalFileName = null },
            },
            copies[1]);
    }

    [Fact]
    public async Task APackHoldsNothingThatIsPrivate()
    {
        await using var library = await OpenLibraryAsync();
        var sound = await AddAsync(library, "horn");
        library.SetSoundFavorite(sound.Id, true);
        library.SetSoundHotkey(sound.Id, new() { Keys = "Ctrl+Numpad1" });
        var export = await PackExport.PrepareAsync(library, [sound.Id]);

        await export.WriteAsync(PackPath, new() { Name = "Mine" }, cancellationToken: _cancellationToken);

        using var archive = await System.IO.Compression.ZipFile.OpenReadAsync(PackPath, _cancellationToken);
        Assert.Equal(["Media/" + sound.Media!.FileName, "pack.json"], archive.Entries.Select(entry => entry.FullName));
        Assert.All(archive.Entries, entry => Assert.Equal(1980, entry.LastWriteTime.Year));
        using var reader = new StreamReader(await archive.GetEntry("pack.json")!.OpenAsync(_cancellationToken));
        Assert.Equal(
            $$"""
            {
              "format": "soundnation-pack",
              "version": 1,
              "name": "Mine",
              "sounds": [
                {
                  "name": "horn",
                  "media": {
                    "sha256": "{{Hash("horn")}}",
                    "extension": ".mp3",
                    "byteLength": 4
                  },
                  "volumeDb": 0
                }
              ]
            }
            """,
            await reader.ReadToEndAsync(_cancellationToken),
            ignoreLineEndingDifferences: true);
    }

    [Fact]
    public async Task SoundsWithoutAUsableFileAreLeftOutOfAPack()
    {
        await using var library = await OpenLibraryAsync();
        var fine = await AddAsync(library, "fine");
        var missing = await AddAsync(library, "missing");
        var shorter = await AddAsync(library, "shorter");
        var unsupported = await AddAsync(library, "unsupported");
        File.Delete(MediaPath("missing"));
        await File.WriteAllTextAsync(MediaPath("shorter"), "x", _cancellationToken);
        library.SetMediaState(unsupported.Media!, MediaState.Unsupported);

        var export = await PackExport.PrepareAsync(library, [missing.Id, fine.Id, shorter.Id, unsupported.Id]);

        Assert.Equal([fine], export.Sounds);
        Assert.Equal([missing, shorter, unsupported], export.LeftOut);
    }

    [Fact]
    public async Task AnExportThatWouldNotBeTakenBackIsNotMade()
    {
        await using var library = await OpenLibraryAsync();
        ImmutableArray<SoundId> ids = [(await AddAsync(library, "horn", frames: 48_000)).Id, (await AddAsync(library, "quack", frames: 48_000)).Id];

        await HasProblemAsync(null, new());
        await HasProblemAsync(PackProblem.TooLarge, new() { MaxSounds = 1 });
        await HasProblemAsync(PackProblem.TooLarge, new() { MaxTotalBytes = 8 });
        await HasProblemAsync(PackProblem.TooLong, new() { MaxDuration = TimeSpan.FromSeconds(1.5) });

        async Task HasProblemAsync(PackProblem? problem, PackLimits limits)
        {
            var export = await PackExport.PrepareAsync(library, ids, limits);
            Assert.Equal(problem, export.Problem);
            if (problem is not null)
            {
                await Assert.ThrowsAsync<PackException>(() => export.WriteAsync(PackPath, new(), cancellationToken: _cancellationToken));
            }
        }
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("damaged")]
    [InlineData("missing")]
    [InlineData("too large")]
    public async Task AnExportThatFailsLeavesTheFileThatWasThere(string how)
    {
        await using var library = await OpenLibraryAsync();
        ImmutableArray<SoundId> ids = [(await AddAsync(library, "horn")).Id, (await AddAsync(library, "quack")).Id];
        await File.WriteAllTextAsync(PackPath, "the one before", _cancellationToken);
        var export = await PackExport.PrepareAsync(library, ids, how == "too large" ? new() { MaxFileBytes = 300 } : new());
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
        switch (how)
        {
            case "damaged":
                await File.WriteAllTextAsync(MediaPath("quack"), "QUACK", _cancellationToken);
                break;
            case "missing":
                File.Delete(MediaPath("quack"));
                break;
        }

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => export.WriteAsync(
            PackPath,
            new(),
            new ListProgress([], _ => (how == "cancelled" ? cancellation : null)?.Cancel()),
            cancellation.Token));

        Assert.Equal(how == "damaged" ? "quack" : null, (exception as PackException)?.SoundName);
        Assert.Equal("the one before", await File.ReadAllTextAsync(PackPath, _cancellationToken));
        Assert.Single(Directory.GetFiles(_directory.Path));

        // Nothing is held open, so it can be tried again.
        File.Delete(PackPath);
    }

    private string PackPath => _directory.Combine("pack.snpack");

    private string MediaPath(string content) => Path.Combine(_directory.Path, "Library", "Media", Hash(content) + ".mp3");

    private Task<SoundLibrary> OpenLibraryAsync() => SoundLibrary.OpenAsync(_directory.Combine("Library"), cancellationToken: _cancellationToken);

    private async Task<Sound> AddAsync(SoundLibrary library, string content, long frames = 0)
    {
        var path = _directory.Combine(Path.Combine("source", content + ".mp3"));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content, _cancellationToken);
        using var stored = await library.Media.StoreAsync(path, _cancellationToken);
        return library.AddSound(stored, new() { FrameCount = frames });
    }

    // Three sounds, two files, one picture.
    private async Task<SoundPack> OpenPackAsync(string quack = "quack", byte[]? picture = null, PackLimits? limits = null)
    {
        var file = new HandMadeZip()
            .Add("pack.json", $$"""
                {
                  "format": "soundnation-pack", "version": 1, "name": "Horns",
                  "sounds": [
                    { "name": "First", "media": {{Media("horn")}}, "image": { "sha256": "{{Hash(_picture)}}" } },
                    { "name": "Second", "media": {{Media("quack")}}, "volumeDb": -3 },
                    { "name": "Again", "media": {{Media("horn")}} }
                  ]
                }
                """)
            .Add(MediaName("horn"), "horn")
            .Add(MediaName("quack"), Encoding.UTF8.GetBytes(quack), deflate: true)
            .Add($"Images/{Hash(_picture)}.png", picture ?? _picture)
            .ToArray();
        await File.WriteAllBytesAsync(PackPath, file, _cancellationToken);
        return await SoundPack.OpenAsync(PackPath, limits ?? PackLimits.Default, _cancellationToken);
    }

    private async Task<SoundAnalysis> DecodeAsync(SoundMedia media, CancellationToken cancellationToken)
    {
        // It is decoded from the library's folder, and only once it is complete.
        Assert.Equal(media.Sha256, Hash(await File.ReadAllBytesAsync(Path.Combine(_directory.Path, "Library", "Media", media.FileName), cancellationToken)));
        _decoded.Add(media.Sha256);
        return new() { FrameCount = 7, AudibleEndFrame = 7 };
    }

    private Task<byte[]> RedrawAsync(byte[] png, CancellationToken cancellationToken)
    {
        Assert.Equal(_picture, png);
        return Task.FromResult(_redrawn);
    }

    private string[] Files(string? folder = null) =>
        [.. (folder is null ? ["Media", "Images"] : new[] { folder })
            .Select(name => Path.Combine(_directory.Path, "Library", name))
            .Where(Directory.Exists)
            .SelectMany(Directory.GetFiles)
            .Select(path => Path.GetFileName(path)!)
            .Order(StringComparer.Ordinal)];

    // Progress<T> reports later, on another thread.
    private sealed class ListProgress(List<int> values, Action<int>? then = null) : IProgress<int>
    {
        public void Report(int value)
        {
            values.Add(value);
            then?.Invoke(value);
        }
    }
}
