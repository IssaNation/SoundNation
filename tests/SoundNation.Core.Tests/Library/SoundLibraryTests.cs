using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Library;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Tests.Library;

public sealed class SoundLibraryTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _clock = new();
    private readonly List<string> _log = [];
    private readonly string _folder;
    private readonly string _path;

    public SoundLibraryTests()
    {
        _folder = _directory.Combine("Library");
        _path = Path.Combine(_folder, SoundLibrary.DocumentFileName);
    }

    public void Dispose() => _directory.Dispose();

    // ---- Changes and events ----

    [Fact]
    public async Task ASoundIsStoredAddedToTheBoardAndThereAfterReopening()
    {
        Sound sound;
        Board board;
        await using (var library = await OpenAsync())
        {
            board = library.AddBoard("Main");
            var changes = Changes(library);
            using var stored = await library.Media.StoreAsync(Source("Horn.MP3", "horn"), _cancellationToken);
            sound = library.AddSound(stored, Measured(-10), board: board.Id);

            Assert.Equal(MediaStoreOutcome.New, stored.Outcome);
            var change = Assert.Single(changes);
            Assert.Equal(LibraryChangeKind.SoundsAdded, change.Kind);
            Assert.Equal(sound.Id, Assert.Single(change.Sounds));
            Assert.Equal(board.Id, Assert.Single(change.Boards));
        }

        await using var reopened = await OpenAsync();
        Assert.Equal(new(DocumentLoadOutcome.Loaded, null, LibraryReadOnlyReason.None, 0, 0), reopened.OpenReport);
        Assert.True(reopened.Snapshot.TryGetSound(sound.Id, out var loaded));
        Assert.Equal(sound, loaded);
        Assert.Equal("Horn", loaded.Name);
        Assert.Equal(Hash("horn") + ".mp3", loaded.Media!.FileName);
        Assert.Equal(4, loaded.Media.ByteLength);
        Assert.Equal("Horn.MP3", loaded.Media.OriginalFileName);
        Assert.Equal(sound.Id, Assert.Single(Assert.Single(reopened.Snapshot.Boards).Items).Sound);
        Assert.Equal(MediaState.Available, reopened.GetMediaState(sound.Id));
        using var reader = new StreamReader(reopened.Media.OpenRead(loaded.Media));
        Assert.Equal("horn", await reader.ReadToEndAsync(_cancellationToken));
        Assert.DoesNotContain(_directory.Path, await File.ReadAllTextAsync(_path, _cancellationToken), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EditsNameTheSoundAndDoNothingWhenNothingChanges()
    {
        await using var library = await OpenAsync();
        var sound = await AddAsync(library, "horn");
        var changes = Changes(library);

        Assert.True(library.RenameSound(sound.Id, " New\n"));
        Assert.True(library.SetSoundVolume(sound.Id, 99));
        Assert.True(library.SetSoundNormalize(sound.Id, false));
        Assert.True(library.RenameSound(sound.Id, "New"));
        Assert.False(library.RenameSound(SoundId.New(), "x"));

        Assert.Equal(3, changes.Count);
        Assert.All(changes, change => Assert.Equal((LibraryChangeKind.SoundsEdited, sound.Id), (change.Kind, change.Sounds.Single())));
        library.Snapshot.TryGetSound(sound.Id, out var edited);
        Assert.Equal(("New", PlaybackGain.MaxVolumeDb, false), (edited!.Name, edited.VolumeDb, edited.Normalize));
    }

    [Fact]
    public async Task AnAnalysisIsStoredForEverySoundWithThatContent()
    {
        await using var library = await OpenAsync();
        var first = await AddAsync(library, "horn");
        var second = await AddAsync(library, "horn");
        var other = await AddAsync(library, "drum");
        var changes = Changes(library);

        Assert.True(library.UpdateAnalysis(Hash("horn"), Measured(-12)));
        Assert.False(library.UpdateAnalysis(Hash("nothing"), Measured(-12)));

        var change = Assert.Single(changes);
        Assert.Equal(LibraryChangeKind.AnalysisUpdated, change.Kind);
        Assert.Equal([first.Id, second.Id], change.Sounds);
        Assert.Equal([-12.0, -12.0, null], library.Snapshot.Sounds.Select(sound => sound.Analysis?.IntegratedLufs));
        Assert.Equal(other.Id, library.Snapshot.Sounds[2].Id);
    }

    [Fact]
    public async Task AnalysisWithInfinityDoesNotStopTheLibraryFromSaving()
    {
        await using var library = await OpenAsync();
        await AddAsync(library, "horn");

        library.UpdateAnalysis(Hash("horn"), Measured(double.NegativeInfinity));
        await library.FlushAsync(_cancellationToken);

        Assert.Null(library.Snapshot.Sounds[0].Analysis);
    }

    [Fact]
    public async Task ARemovedSoundLeavesEveryBoard()
    {
        await using var library = await OpenAsync();
        var horn = await AddAsync(library, "horn");
        var drum = await AddAsync(library, "drum");
        var first = library.AddBoard("A");
        var second = library.AddBoard();
        library.SetBoardSounds(first.Id, [drum.Id, horn.Id]);
        library.SetBoardSounds(second.Id, [drum.Id]);
        var changes = Changes(library);

        Assert.Equal(1, library.RemoveSounds([horn.Id, SoundId.New()]));
        Assert.Equal(0, library.RemoveSounds([horn.Id]));

        var change = Assert.Single(changes);
        Assert.Equal(LibraryChangeKind.SoundsRemoved, change.Kind);
        Assert.Equal(horn.Id, Assert.Single(change.Sounds));
        Assert.Equal(first.Id, Assert.Single(change.Boards));
        Assert.Equal(drum.Id, Assert.Single(library.Snapshot.Sounds).Id);
        Assert.All(library.Snapshot.Boards, board => Assert.Equal(drum.Id, Assert.Single(board.Items).Sound));
        Assert.Equal(MediaState.Unknown, library.GetMediaState(horn.Id));
    }

    [Fact]
    public async Task BoardsAreRenamedMovedFilledAndRemoved()
    {
        await using var library = await OpenAsync();
        var horn = await AddAsync(library, "horn");
        var drum = await AddAsync(library, "drum");
        var a = library.AddBoard("A");
        var b = library.AddBoard("B");
        var c = library.AddBoard("");

        Assert.Equal("Board 3", c.Name);
        Assert.True(library.MoveBoard(c.Id, -5));
        Assert.True(library.RenameBoard(b.Id, "Better"));
        Assert.True(library.SetBoardSounds(a.Id, [horn.Id, SoundId.New(), drum.Id, horn.Id]));
        Assert.True(library.AddToBoard(b.Id, horn.Id));
        Assert.True(library.AddToBoard(b.Id, horn.Id));
        Assert.False(library.AddToBoard(b.Id, SoundId.New()));
        Assert.False(library.MoveBoard(BoardId.New(), 0));

        Assert.Equal(["Board 3", "A", "Better"], library.Snapshot.Boards.Select(board => board.Name));
        library.Snapshot.TryGetBoard(a.Id, out var filled);
        Assert.Equal([horn.Id, drum.Id], filled!.Items.Select(item => item.Sound));
        library.Snapshot.TryGetBoard(b.Id, out var added);
        Assert.Equal(horn.Id, Assert.Single(added!.Items).Sound);
        Assert.True(library.RemoveBoard(a.Id));
        Assert.False(library.RemoveBoard(a.Id));
        Assert.Equal(2, library.Snapshot.Sounds.Length);
    }

    [Fact]
    public async Task ReorderingABoardKeepsWhatANewerBuildStoredInItsItems()
    {
        var (horn, drum) = (SoundId.New(), SoundId.New());
        var board = BoardId.New();
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(
            _path,
            $$"""
            { "schemaVersion": 1, "sounds": [ { "id": "{{horn}}", "name": "h" }, { "id": "{{drum}}", "name": "d" } ],
              "boards": [ { "id": "{{board}}", "name": "b", "items": [ { "sound": "{{horn}}", "size": 2 }, { "sound": "{{drum}}" } ] } ] }
            """,
            _cancellationToken);
        await using var library = await OpenAsync();

        library.SetBoardSounds(board, [drum, horn]);

        Assert.Equal(2, library.Snapshot.Boards[0].Items[1].UnknownKeys!["size"].GetInt32());
    }

    // ---- Saving ----

    [Fact]
    public async Task ChangesAreSavedTogetherAfterAShortDelay()
    {
        await using var library = await OpenAsync();
        library.AddBoard("A");
        Assert.Equal(LibrarySaveStatus.Pending, library.SaveStatus);

        _clock.Advance(TimeSpan.FromMilliseconds(200));
        library.AddBoard("B");
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(LibrarySaveStatus.Pending, library.SaveStatus);
        Assert.False(File.Exists(_path));

        _clock.Advance(TimeSpan.FromMilliseconds(100));
        await WaitForAsync(library, LibrarySaveStatus.Saved);
        Assert.True(File.Exists(_path));
        Assert.False(File.Exists(_path + ".bak"));
    }

    [Fact]
    public async Task ASteadyStreamOfChangesIsStillSavedWithinTwoSeconds()
    {
        await using var library = await OpenAsync();
        for (var i = 0; i < 9; i++)
        {
            library.AddBoard();
            _clock.Advance(TimeSpan.FromMilliseconds(200));
        }

        Assert.False(File.Exists(_path));
        library.AddBoard();
        _clock.Advance(TimeSpan.FromMilliseconds(200));

        await WaitForAsync(library, LibrarySaveStatus.Saved);
    }

    [Fact]
    public async Task AFailedSaveIsShownAndTriedAgain()
    {
        await using var library = await OpenAsync();
        library.AddBoard("A");
        await library.FlushAsync(_cancellationToken);

        library.AddBoard("B");
        await using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => library.FlushAsync(_cancellationToken));
            Assert.Equal(LibrarySaveStatus.Failed, library.SaveStatus);
        }

        _clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Equal(LibrarySaveStatus.Failed, library.SaveStatus);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await WaitForAsync(library, LibrarySaveStatus.Saved);
    }

    [Fact]
    public async Task ClosingSavesAndLaterChangesAreRefused()
    {
        var library = await OpenAsync();
        library.AddBoard("A");
        await library.DisposeAsync();
        await library.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => library.AddBoard("B"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => library.Media.StoreAsync(Source("a.wav", "a"), _cancellationToken));
        await using var reopened = await OpenAsync();
        Assert.Equal("A", Assert.Single(reopened.Snapshot.Boards).Name);
    }

    [Fact]
    public async Task ConcurrentChangesAreAllSaved()
    {
        await using (var library = await SoundLibrary.OpenAsync(_folder, cancellationToken: _cancellationToken))
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(
                async () =>
                {
                    for (var i = 0; i < 25; i++)
                    {
                        library.AddBoard(string.Create(CultureInfo.InvariantCulture, $"{worker}-{i}"));
                        if (i % 10 == 0)
                        {
                            await library.FlushAsync(_cancellationToken);
                        }
                    }
                },
                _cancellationToken)));
        }

        await using var reopened = await OpenAsync();
        Assert.Equal(200, reopened.Snapshot.Boards.Select(board => board.Name).Distinct().Count());
        Assert.Equal(0, reopened.OpenReport.Repairs);
    }

    // ---- Read-only ----

    [Fact]
    public async Task ASecondCopyOpensTheLibraryReadOnlyAndChangesNothing()
    {
        await using var first = await OpenAsync();
        var sound = await AddAsync(first, "horn");
        await first.FlushAsync(_cancellationToken);
        await File.WriteAllTextAsync(MediaPath(Hash("orphan") + ".wav"), "orphan", _cancellationToken);
        var before = AllFiles();

        await using (var second = await OpenAsync())
        {
            Assert.Equal(LibraryReadOnlyReason.InUseElsewhere, second.ReadOnlyReason);
            Assert.Equal(MediaState.Available, second.GetMediaState(sound.Id));
            var refused = Assert.Throws<LibraryReadOnlyException>(() => second.AddBoard("x"));
            Assert.Equal(LibraryReadOnlyReason.InUseElsewhere, refused.Reason);
            await Assert.ThrowsAsync<LibraryReadOnlyException>(() => second.Media.StoreAsync(Source("a.wav", "a"), _cancellationToken));
            await Assert.ThrowsAsync<LibraryReadOnlyException>(() => second.RelinkFromFolderAsync(_directory.Path, _cancellationToken));
            await second.FlushAsync(_cancellationToken);
        }

        Assert.Equal(before, AllFiles());
        await first.DisposeAsync();
        await using var third = await OpenAsync();
        Assert.Equal(LibraryReadOnlyReason.None, third.ReadOnlyReason);
    }

    [Fact]
    public async Task ALibraryThatOnlyNewerBuildsMayChangeIsPlayableAndUntouched()
    {
        var sound = await CreateWithSoundAsync("horn");
        var json = (await File.ReadAllTextAsync(_path, _cancellationToken))
            .Replace("\"schemaVersion\": 1,", "\"schemaVersion\": 2, \"minimumWriterVersion\": 2,", StringComparison.Ordinal);
        await File.WriteAllTextAsync(_path, json, _cancellationToken);
        await File.WriteAllTextAsync(MediaPath(Hash("orphan") + ".wav"), "orphan", _cancellationToken);
        var before = AllFiles();

        await using (var library = await OpenAsync())
        {
            Assert.Equal(LibraryReadOnlyReason.NewerVersion, library.ReadOnlyReason);
            Assert.Equal(MediaState.Available, library.GetMediaState(sound.Id));
            Assert.Throws<LibraryReadOnlyException>(() => library.RemoveSounds([sound.Id]));
        }

        Assert.Equal(before, AllFiles());
        Assert.Equal(json, await File.ReadAllTextAsync(_path, _cancellationToken));
    }

    [Fact]
    public async Task AFolderThatCannotBeWrittenToOpensReadOnly()
    {
        var sound = await CreateWithSoundAsync("horn");

        // A folder in the lock file's place stands in for a folder without write access.
        Directory.CreateDirectory(Path.Combine(_folder, "library.lock"));
        await using var library = await OpenAsync();

        Assert.Equal(LibraryReadOnlyReason.FolderNotWritable, library.ReadOnlyReason);
        Assert.Equal(MediaState.Available, library.GetMediaState(sound.Id));
    }

    // ---- The media folder ----

    [Fact]
    public async Task TheSameContentIsStoredOnce()
    {
        await using var library = await OpenAsync();
        await AddAsync(library, "horn");

        using var again = await library.Media.StoreAsync(Source("other name # 100%.mp3", "horn"), _cancellationToken);

        Assert.Equal(MediaStoreOutcome.AlreadyStored, again.Outcome);
        Assert.Equal(Hash("horn") + ".mp3", Assert.Single(MediaFiles()));
    }

    [Theory]
    [InlineData("HORN")] // the same length, so only the hash tells
    [InlineData("ho")]
    [InlineData("")]
    public async Task AGoodImportReplacesADamagedFileAndItsSoundsPlayAgain(string damaged)
    {
        var sound = await CreateWithSoundAsync("horn");
        await File.WriteAllTextAsync(MediaPath(sound.Media!.FileName), damaged, _cancellationToken);
        await using var library = await OpenAsync();
        library.SetMediaState(sound.Media, MediaState.Damaged);
        var states = new List<MediaStateChange>();
        library.MediaStateChanged += (_, change) => states.Add(change);

        // Even though this import is given up, as when its sound is in the library already.
        using (var stored = await library.Media.StoreAsync(Source("again.mp3", "horn"), _cancellationToken))
        {
            Assert.Equal(MediaStoreOutcome.ReplacedDamaged, stored.Outcome);
        }

        Assert.Equal("horn", await File.ReadAllTextAsync(MediaPath(sound.Media.FileName), _cancellationToken));
        Assert.Equal(MediaState.Available, library.GetMediaState(sound.Id));
        var change = Assert.Single(states);
        Assert.Equal((MediaState.Available, sound.Id), (change.State, change.Sounds.Single()));
        Assert.Single(MediaFiles());
    }

    [Fact]
    public async Task AnImportThatIsGivenUpDeletesOnlyWhatItAdded()
    {
        await using var library = await OpenAsync();
        await AddAsync(library, "horn");

        (await library.Media.StoreAsync(Source("new.wav", "new"), _cancellationToken)).Dispose();
        (await library.Media.StoreAsync(Source("horn.mp3", "horn"), _cancellationToken)).Dispose();

        Assert.Equal(Hash("horn") + ".mp3", Assert.Single(MediaFiles()));
    }

    [Fact]
    public async Task AnImportThatIsGivenUpDoesNotDeleteTheFileAnotherOneIsUsing()
    {
        await using var library = await OpenAsync();
        var first = await library.Media.StoreAsync(Source("a.mp3", "horn"), _cancellationToken);
        using var second = await library.Media.StoreAsync(Source("b.mp3", "horn"), _cancellationToken);

        first.Dispose();
        var sound = library.AddSound(second);
        second.Dispose();

        Assert.Equal(MediaState.Available, library.CheckMedia(sound.Id));
        Assert.Throws<ObjectDisposedException>(() => library.AddSound(first));
    }

    [Fact]
    public async Task AGivenUpImportOfAMissingFileStillRestoresIt()
    {
        var sound = await CreateWithSoundAsync("horn");
        File.Delete(MediaPath(sound.Media!.FileName));
        await using var library = await OpenAsync();
        Assert.Equal(MediaState.Missing, library.GetMediaState(sound.Id));

        (await library.Media.StoreAsync(Source("again.mp3", "horn"), _cancellationToken)).Dispose();

        Assert.Equal(MediaState.Available, library.CheckMedia(sound.Id));
    }

    [Fact]
    public async Task AFailedOrCancelledImportLeavesNothingBehind()
    {
        await using var library = await OpenAsync();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => library.Media.StoreAsync(Source("a.wav", "a"), cancelled.Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => library.Media.StoreAsync(Source("a.txt", "a"), _cancellationToken));
        await Assert.ThrowsAsync<FileNotFoundException>(() => library.Media.StoreAsync(_directory.Combine("none.wav"), _cancellationToken));
        var beingWritten = Source("open.wav", "a");
        await using (new FileStream(beingWritten, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            await Assert.ThrowsAsync<IOException>(() => library.Media.StoreAsync(beingWritten, _cancellationToken));
        }

        Assert.Empty(MediaFiles());
    }

    [Fact]
    public async Task OnlyValidMediaCanBeOpened()
    {
        await using var library = await OpenAsync();

        Assert.Throws<ArgumentException>(() => library.Media.OpenRead(new() { Sha256 = @"..\..\secret", Extension = ".wav" }));
    }

    [Fact]
    public async Task MediaStatesFollowTheFilesAndWhatDecodingFound()
    {
        var horn = await CreateWithSoundAsync("horn");
        var file = MediaPath(horn.Media!.FileName);
        await File.WriteAllTextAsync(file, "too long", _cancellationToken);
        await using var library = await OpenAsync();
        Assert.Equal(MediaState.Damaged, library.GetMediaState(horn.Id));

        File.Delete(file);
        await library.CheckAllMediaAsync(_cancellationToken);
        Assert.Equal(MediaState.Missing, library.GetMediaState(horn.Id));

        await File.WriteAllTextAsync(file, "horn", _cancellationToken);
        Assert.Equal(MediaState.Available, library.CheckMedia(horn.Id));

        library.SetMediaState(horn.Media, MediaState.Unsupported);
        Assert.Equal(MediaState.Unsupported, library.GetMediaState(horn.Id));
    }

    // ---- The sweep ----

    [Fact]
    public async Task ARemovedSoundsFileIsDeletedOnlyOnceThePreviousCopyDoesNotNameIt()
    {
        var sound = await CreateWithSoundAsync("horn");
        var file = MediaPath(sound.Media!.FileName);
        await using (var library = await OpenAsync())
        {
            library.RemoveSounds([sound.Id]);
            await library.FlushAsync(_cancellationToken);
            Assert.True(File.Exists(file));
        }

        // library.json.bak still has the sound.
        await using (var library = await OpenAsync())
        {
            Assert.Equal(0, library.OpenReport.DeletedMediaFiles);
            Assert.True(File.Exists(file));
            library.AddBoard("any other change");
        }

        await using (var library = await OpenAsync())
        {
            Assert.Equal(1, library.OpenReport.DeletedMediaFiles);
            Assert.False(File.Exists(file));
        }
    }

    [Fact]
    public async Task TheSweepTouchesOnlyFilesTheLibraryCouldHaveMade()
    {
        await CreateWithSoundAsync("horn");
        string[] foreign = ["notes.txt", "my song.mp3", new string('A', 64) + ".mp3", new string('a', 64) + ".exe"];
        foreach (var name in foreign.Append(Hash("orphan") + ".wav").Append(".import-0123.tmp"))
        {
            await File.WriteAllTextAsync(MediaPath(name), "x", _cancellationToken);
        }

        await using var library = await OpenAsync();

        Assert.Equal(1, library.OpenReport.DeletedMediaFiles);
        Assert.Equal(foreign.Append(Hash("horn") + ".mp3").Order(StringComparer.Ordinal), MediaFiles());
    }

    [Fact]
    public async Task WhatAKilledSaveLeftIsDeletedByTheCopyThatOwnsTheLibrary()
    {
        await CreateWithSoundAsync("horn");
        var abandoned = $"{_path}.{Guid.NewGuid():N}.tmp";
        string[] foreign = [_path + ".tmp", _path + ".mine.tmp", Path.Combine(_folder, $"other.json.{Guid.NewGuid():N}.tmp")];
        await using (await OpenAsync())
        {
            foreach (var path in foreign.Append(abandoned))
            {
                await File.WriteAllTextAsync(path, "{", _cancellationToken);
            }

            // It could be a save the first copy is making right now.
            await using var second = await OpenAsync();
            Assert.Equal(LibraryReadOnlyReason.InUseElsewhere, second.ReadOnlyReason);
            Assert.True(File.Exists(abandoned));
        }

        await using var library = await OpenAsync();

        Assert.False(File.Exists(abandoned));
        Assert.All(foreign, path => Assert.True(File.Exists(path)));
    }

    [Fact]
    public async Task NothingIsSweptAfterAResetNorAtLaterOpens()
    {
        var sound = await CreateWithSoundAsync("horn");
        await File.WriteAllTextAsync(_path, "broken", _cancellationToken);
        File.Delete(_path + ".bak");

        await using (var library = await OpenAsync())
        {
            Assert.Equal(DocumentLoadOutcome.Reset, library.OpenReport.Outcome);
            Assert.Equal("broken", await File.ReadAllTextAsync(library.OpenReport.KeptAs!, _cancellationToken));
            library.AddBoard("A");
            await library.FlushAsync(_cancellationToken);
            library.AddBoard("B");
        }

        // The load is clean again, but the kept file may still be repaired by hand.
        for (var i = 0; i < 2; i++)
        {
            await using var library = await OpenAsync();
            Assert.Equal(DocumentLoadOutcome.Loaded, library.OpenReport.Outcome);
            Assert.True(File.Exists(MediaPath(sound.Media!.FileName)));
        }
    }

    [Theory]
    [InlineData("""{ }""", "{}")] // lists missing: repaired
    [InlineData("""{ "schemaVersion": 1, "sounds": [], "boards": [ { "id": "x", "name": "A", "items": [] } ] }""", null)] // repaired
    [InlineData("""{ "schemaVersion": 2, "sounds": [], "boards": [] }""", null)] // written by a newer build
    [InlineData("""{ "schemaVersion": 1, "sounds": [], "boards": [] }""", "broken")] // the previous copy is unreadable
    [InlineData("""{ "schemaVersion": 1, "sounds": [], "boards": [] }""", """{ "schemaVersion": 2, "sounds": [], "boards": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "sounds": [], "boards": [] }""", """{ "schemaVersion": 1, "sounds": [ { "id": "x" } ], "boards": [] }""")]
    [InlineData(null, """{ "schemaVersion": 1, "sounds": [], "boards": [] }""")] // recovered
    [InlineData(null, null)] // no library at all
    public async Task NothingIsSweptWhenAnythingAboutTheLoadWasUnusual(string? main, string? previous)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Media"));
        var orphan = MediaPath(Hash("orphan") + ".wav");
        await File.WriteAllTextAsync(orphan, "orphan", _cancellationToken);
        if (main is not null)
        {
            await File.WriteAllTextAsync(_path, main, _cancellationToken);
        }

        if (previous is not null)
        {
            await File.WriteAllTextAsync(_path + ".bak", previous, _cancellationToken);
        }

        await using var library = await OpenAsync();

        Assert.Equal(0, library.OpenReport.DeletedMediaFiles);
        Assert.True(File.Exists(orphan));
    }

    [Theory]
    [InlineData("\"extension\": \".mp3\"", "\"extension\": \".MP3\"", true)]
    [InlineData("$hash", "$HASH", true)]
    [InlineData("\"extension\": \".mp3\"", "\"extension\": \".wav\"", false)] // possible, but not this file's
    [InlineData("\"extension\": \".mp3\"", "\"extension\": \".mp\"", false)]
    [InlineData("\"media\"", "\"meda\"", false)]
    [InlineData("$hash", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)] // valid, but wrong
    [InlineData("\"sounds\"", "\"Sounds\"", false)]
    [InlineData("\"boards\": []", "\"sounds\": [], \"boards\": []", false)] // a second list
    public async Task AHandEditNeverCostsAFileAtALaterOpen(string text, string edited, bool plays)
    {
        var sound = await CreateWithSoundAsync("horn");
        var file = MediaPath(sound.Media!.FileName);
        var json = await File.ReadAllTextAsync(_path, _cancellationToken);
        var changed = json.Replace(
            text.Replace("$hash", sound.Media.Sha256, StringComparison.Ordinal),
            edited.Replace("$HASH", sound.Media.Sha256.ToUpperInvariant(), StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.NotEqual(json, changed);
        await File.WriteAllTextAsync(_path, changed, _cancellationToken);

        // Every open but the first is a normal one, and each ends in a save, so nothing on disk but a copy
        // kept aside can still name the file after a few.
        for (var i = 0; i < 4; i++)
        {
            await using var library = await OpenAsync();
            Assert.True(File.Exists(file), $"Deleted by open {i + 1}.");
            Assert.Equal(plays, library.GetMediaState(sound.Id) == MediaState.Available);
            library.AddBoard();
        }
    }

    [Fact]
    public async Task ADocumentWhoseMediaWasDroppedIsKeptAside()
    {
        await CreateWithSoundAsync("horn");
        var edited = (await File.ReadAllTextAsync(_path, _cancellationToken)).Replace("\".mp3\"", "\".mp\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(_path, edited, _cancellationToken);

        await using (var library = await OpenAsync())
        {
            Assert.Equal((DocumentLoadOutcome.Loaded, 1), (library.OpenReport.Outcome, library.OpenReport.Repairs));
            Assert.Equal(edited, await File.ReadAllTextAsync(library.OpenReport.KeptAs!, _cancellationToken));
        }

        // Once, not at every open.
        await using var reopened = await OpenAsync();
        Assert.Null(reopened.OpenReport.KeptAs);
        Assert.Single(Directory.GetFiles(_folder, "*.unreadable-*"));
    }

    [Fact]
    public async Task SoundsLostWithTheLastSaveKeepTheirFiles()
    {
        await CreateWithSoundAsync("horn");
        Sound last;
        await using (var library = await OpenAsync())
        {
            last = await AddAsync(library, "drum");
        }

        // As after a crash between the two renames of a save, or when another program removed the file.
        File.Delete(_path);
        for (var i = 0; i < 4; i++)
        {
            await using var library = await OpenAsync();
            Assert.Equal("horn", Assert.Single(library.Snapshot.Sounds).Name);
            Assert.True(File.Exists(MediaPath(last.Media!.FileName)), $"Deleted by open {i + 1}.");
            library.AddBoard();
        }
    }

    [Theory]
    [InlineData("5")]
    [InlineData("null")]
    [InlineData("\"bad\"")]
    [InlineData("{ \"a\": [ 1, 2 ] }")]
    public async Task AnInvalidIdInALargeLibraryChangesOnlyItself(string id)
    {
        // Far more than is read at once, with the invalid ID at the start, in the middle and at the end.
        const int Count = 600;
        Directory.CreateDirectory(_folder);
        var sounds = Enumerable.Range(0, Count)
            .Select(i => $$"""{ "id": {{(i % 299 == 0 ? id : $"\"{Guid.NewGuid()}\"")}}, "name": "{{i}}" }""");
        var json = $$"""{ "schemaVersion": 1, "sounds": [ {{string.Join(",\n", sounds)}} ], "boards": [] }""";
        Assert.True(json.Length > 32_000);
        await File.WriteAllTextAsync(_path, json, _cancellationToken);

        await using var library = await OpenAsync();

        Assert.Equal((DocumentLoadOutcome.Loaded, 3), (library.OpenReport.Outcome, library.OpenReport.Repairs));
        Assert.Equal(Count, library.Snapshot.Sounds.Length);
    }

    [Fact]
    public async Task RepairsAreSavedSoNewIdsStay()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(_path, """{ "schemaVersion": 1, "sounds": [ { "name": "A" } ], "boards": [] }""", _cancellationToken);
        SoundId id;
        await using (var library = await OpenAsync())
        {
            Assert.Equal(1, library.OpenReport.Repairs);
            id = library.Snapshot.Sounds[0].Id;
            Assert.Equal(MediaState.Missing, library.GetMediaState(id));
        }

        await using var reopened = await OpenAsync();
        Assert.Equal(0, reopened.OpenReport.Repairs);
        Assert.Equal(id, reopened.Snapshot.Sounds[0].Id);
    }

    [Fact]
    public async Task ANewerDocumentThatMayBeSavedKeepsItsVersionAndKeys()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(
            _path,
            """{ "schemaVersion": 5, "minimumWriterVersion": 1, "sounds": [], "boards": [], "future": 1 }""",
            _cancellationToken);
        await using (var library = await OpenAsync())
        {
            library.AddBoard("A");
        }

        var saved = await File.ReadAllTextAsync(_path, _cancellationToken);
        Assert.Contains("\"schemaVersion\": 5", saved, StringComparison.Ordinal);
        Assert.Contains("\"minimumWriterVersion\": 1", saved, StringComparison.Ordinal);
        Assert.Contains("\"future\": 1", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLogHoldsNoPathsOrNames()
    {
        await CreateWithSoundAsync("horn");
        await File.WriteAllTextAsync(_path, "broken", _cancellationToken);
        await using var library = await OpenAsync();

        Assert.NotEmpty(_log);
        Assert.All(_log, line => Assert.DoesNotContain(_directory.Path, line, StringComparison.OrdinalIgnoreCase));
    }

    // ---- Relinking ----

    [Fact]
    public async Task TheSameFileUnderAnotherNameRestoresEverySoundThatUsedIt()
    {
        Sound first;
        Sound second;
        await using (var library = await OpenAsync())
        {
            first = await AddAsync(library, "horn", Measured(-10));
            second = await AddAsync(library, "horn");
        }

        File.Delete(MediaPath(first.Media!.FileName));
        await using var reopened = await OpenAsync();
        var changes = Changes(reopened);

        // The extension does not have to be one that could be imported.
        var outcome = await reopened.RelinkFromFileAsync(first.Id, Source("horn.backup", "horn"), cancellationToken: _cancellationToken);

        Assert.Equal(RelinkOutcome.Relinked, outcome);
        Assert.Equal(MediaState.Available, reopened.CheckMedia(first.Id));
        Assert.Equal(MediaState.Available, reopened.CheckMedia(second.Id));
        reopened.Snapshot.TryGetSound(first.Id, out var restored);
        Assert.Equal(first, restored);
        Assert.Empty(changes);
    }

    [Fact]
    public async Task DifferentContentIsTakenOnlyAfterConfirming()
    {
        await using var library = await OpenAsync();
        var sound = await AddAsync(library, "horn", Measured(-10));
        library.SetSoundVolume(sound.Id, -6);
        File.Delete(MediaPath(sound.Media!.FileName));
        library.CheckMedia(sound.Id);
        var other = Source("drum.wav", "drum");

        Assert.Equal(RelinkOutcome.DifferentContent, await library.RelinkFromFileAsync(sound.Id, other, cancellationToken: _cancellationToken));
        Assert.Empty(MediaFiles());
        Assert.Equal(MediaState.Missing, library.GetMediaState(sound.Id));

        var changes = Changes(library);
        Assert.Equal(
            RelinkOutcome.Relinked,
            await library.RelinkFromFileAsync(sound.Id, other, acceptDifferentContent: true, _cancellationToken));

        Assert.Equal((LibraryChangeKind.MediaReplaced, sound.Id), (Assert.Single(changes).Kind, changes[0].Sounds.Single()));
        library.Snapshot.TryGetSound(sound.Id, out var replaced);
        Assert.Equal(Hash("drum") + ".wav", replaced!.Media!.FileName);
        Assert.Null(replaced.Analysis);
        Assert.Equal(("horn", -6.0), (replaced.Name, replaced.VolumeDb));
        Assert.Equal(MediaState.Available, library.CheckMedia(sound.Id));
        Assert.Equal(RelinkOutcome.UnknownSound, await library.RelinkFromFileAsync(SoundId.New(), other, cancellationToken: _cancellationToken));
    }

    [Fact]
    public async Task ContentAnotherSoundHasBringsItsMeasurements()
    {
        await using var library = await OpenAsync();
        var horn = await AddAsync(library, "horn", Measured(-10));
        var drum = await AddAsync(library, "drum", Measured(-20));

        await library.RelinkFromFileAsync(drum.Id, Source("other.wav", "horn"), acceptDifferentContent: true, _cancellationToken);
        var added = await AddAsync(library, "horn");

        library.Snapshot.TryGetSound(drum.Id, out var relinked);
        Assert.Equal(horn.Analysis, relinked!.Analysis);
        Assert.Equal(horn.Analysis, added.Analysis);
    }

    [Fact]
    public async Task AFolderIsSearchedByContentAndLookalikesAreIgnored()
    {
        await using var library = await OpenAsync();
        var horn = await AddAsync(library, "horn");
        var damaged = await AddAsync(library, "drum");
        var lost = await AddAsync(library, "bell!");
        var fine = await AddAsync(library, "gong!!");
        File.Delete(MediaPath(horn.Media!.FileName));
        File.Delete(MediaPath(lost.Media!.FileName));
        await File.WriteAllTextAsync(MediaPath(damaged.Media!.FileName), "DRUM", _cancellationToken);
        await library.CheckAllMediaAsync(_cancellationToken);
        library.SetMediaState(damaged.Media, MediaState.Damaged);

        var folder = _directory.Combine("found");
        Directory.CreateDirectory(Path.Combine(folder, "a", "b"));
        await File.WriteAllTextAsync(Path.Combine(folder, "horn.mp3"), "fake", _cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "a", "renamed"), "horn", _cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "a", "b", "x.dat"), "drum", _cancellationToken);

        var result = await library.RelinkFromFolderAsync(folder, _cancellationToken);

        Assert.Equal(new(Restored: 2, StillMissing: 1), result);
        Assert.Equal(MediaState.Available, library.CheckMedia(horn.Id));
        Assert.Equal("drum", await File.ReadAllTextAsync(MediaPath(damaged.Media.FileName), _cancellationToken));
        Assert.Equal(MediaState.Missing, library.GetMediaState(lost.Id));
        Assert.Equal(MediaState.Available, library.GetMediaState(fine.Id));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => library.RelinkFromFolderAsync(_directory.Combine("nowhere"), _cancellationToken));
    }

    private static string Hash(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static SoundAnalysis Measured(double lufs) => new() { FrameCount = 100, AudibleEndFrame = 100, IntegratedLufs = lufs };

    private static List<LibraryChange> Changes(SoundLibrary library)
    {
        var changes = new List<LibraryChange>();
        library.Changed += (_, change) => changes.Add(change);
        return changes;
    }

    private async Task WaitForAsync(SoundLibrary library, LibrarySaveStatus status)
    {
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
        giveUp.CancelAfter(TimeSpan.FromSeconds(30));
        while (library.SaveStatus != status)
        {
            await Task.Delay(5, giveUp.Token);
        }
    }

    private Task<SoundLibrary> OpenAsync() => SoundLibrary.OpenAsync(_folder, _clock, _log.Add, _cancellationToken);

    private async Task<Sound> CreateWithSoundAsync(string content)
    {
        await using var library = await OpenAsync();
        return await AddAsync(library, content);
    }

    private async Task<Sound> AddAsync(SoundLibrary library, string content, SoundAnalysis? analysis = null)
    {
        using var stored = await library.Media.StoreAsync(Source(content + ".mp3", content), _cancellationToken);
        return library.AddSound(stored, analysis);
    }

    private string Source(string name, string content)
    {
        var folder = _directory.Combine("source");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private string MediaPath(string name) => Path.Combine(_folder, "Media", name);

    private IEnumerable<string> MediaFiles() => Directory.Exists(Path.Combine(_folder, "Media"))
        ? Directory.GetFiles(Path.Combine(_folder, "Media")).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)
        : [];

    private string[] AllFiles() => [.. Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
}
