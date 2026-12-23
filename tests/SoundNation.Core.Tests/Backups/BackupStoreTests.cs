using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Backups;
using SoundNation.Core.Library;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;
using SoundNation.Core.Storage;
using SoundNation.Core.Updates;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.Core.Tests.Backups;

/// <summary>
/// When backups are made and deleted, what they protect, and restoring one: whatever happens in between, the user has
/// either the files as they were or those of the backup, and the other ones in a backup.
/// </summary>
public sealed class BackupStoreTests : IDisposable
{
    private const string Version = "1.0.0";

    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _clock = new(new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
    private readonly List<string> _log = [];
    private readonly string _library;
    private readonly string _settings;
    private readonly string _backups;

    public BackupStoreTests()
    {
        _library = _directory.Combine(Path.Combine("Local", "Library", "library.json"));
        _settings = _directory.Combine(Path.Combine("Roaming", "settings.json"));
        _backups = _directory.Combine(Path.Combine("Local", "Backups"));
        Directory.CreateDirectory(Path.GetDirectoryName(_library)!);
        Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
    }

    public void Dispose() => _directory.Dispose();

    // ---- Making backups ----

    [Fact]
    public void WithoutFilesThereIsNothingToBackUp()
    {
        Assert.Equal(new(), Run());

        Assert.False(Directory.Exists(_backups));
        Assert.Empty(Store().List());
    }

    [Fact]
    public void ABackupHoldsBothFilesByteForByte()
    {
        // With a byte order mark, a comment and an unknown key, none of which saving again would keep.
        var library = "\uFEFF{ /* mine */ \"schemaVersion\": 1, \"sounds\": [ { \"name\": \"A\" }, { \"name\": \"B\" } ], \"boards\": [] }";
        File.WriteAllText(_library, library);
        File.WriteAllText(_settings, """{ "future": 1 }""");

        Run();

        var backup = Assert.Single(Store().List());
        Assert.Equal(
            new Backup("20261222T100000Z-daily.zip", _clock.GetUtcNow(), BackupReason.Daily) { IsReadable = true, Sounds = 2, Parts = BackupParts.Library | BackupParts.Settings },
            backup);
        Assert.Equal(File.ReadAllBytes(_library), Read(backup, "library.json"));
        Assert.Equal(File.ReadAllBytes(_settings), Read(backup, "settings.json"));
        Assert.Equal([backup.FileName], BackupFiles());
    }

    [Fact]
    public void ADayGetsOneBackupAndOnlyIfSomethingChanged()
    {
        WriteLibrary("A");
        Run();
        WriteLibrary("B");
        Run();
        Assert.Single(BackupFiles());

        _clock.Advance(TimeSpan.FromDays(1));
        Run();
        Run();
        Assert.Equal(["20261222T100000Z-daily.zip", "20261223T100000Z-daily.zip"], BackupFiles());

        // Nothing changed since the last one.
        _clock.Advance(TimeSpan.FromDays(1));
        Run();
        Assert.Equal(2, BackupFiles().Length);

        // Later that day something did.
        WriteLibrary("C");
        _clock.Advance(TimeSpan.FromHours(1));
        Run();
        Assert.Equal(3, BackupFiles().Length);
    }

    [Fact]
    public void ADayIsOneWhereTheUserIs()
    {
        _clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-9), "test", "test"));
        WriteLibrary("A");
        Run();

        // Midnight in Greenwich, three in the afternoon here.
        _clock.Advance(TimeSpan.FromHours(14));
        WriteLibrary("B");
        Run();

        Assert.Single(BackupFiles());
    }

    [Fact]
    public void AnotherVersionBacksUpWhatTheLastOneLeft()
    {
        WriteLibrary("A");
        Run();

        // On the same day and without a change, so that it is known from when on this version was here.
        Run("2.0.0");
        Run("2.0.0");
        Assert.Equal(["20261222T100000Z-daily.zip", "20261222T100000Z-version-2.zip"], BackupFiles());

        // Going back is a change of version too.
        WriteLibrary("B");
        Run("1.0.0");
        Assert.Equal(
            ["20261222T100000Z-version-3.zip", "20261222T100000Z-version-2.zip", "20261222T100000Z-daily.zip"],
            Store().List().Select(backup => backup.FileName));
    }

    [Fact]
    public void TheLastTenDailyBackupsAndTheLastFiveOthersStay()
    {
        Directory.CreateDirectory(_backups);
        string[] foreign = ["notes.txt", "mine.zip", "20261222T100000Z.zip", "2026-daily.zip", "20261222T100000Z-daily-x.zip"];
        foreach (var name in foreign)
        {
            File.WriteAllText(Path.Combine(_backups, name), "x");
        }

        for (var i = 0; i < 30; i++)
        {
            WriteLibrary(i.ToString(CultureInfo.InvariantCulture));
            Run(i % 3 == 0 ? $"{i}.0.0" : $"{i - (i % 3)}.0.0");
            _clock.Advance(TimeSpan.FromDays(1));
        }

        var backups = Store().List();
        Assert.Equal(10, backups.Count(backup => backup.Reason == BackupReason.Daily));
        Assert.Equal(5, backups.Count(backup => backup.Reason == BackupReason.NewVersion));

        // The newest ones.
        Assert.Equal(15, backups.Count(backup => backup.CreatedUtc >= _clock.GetUtcNow().AddDays(-16)));
        Assert.All(foreign, name => Assert.True(File.Exists(Path.Combine(_backups, name))));
    }

    [Fact]
    public void NoOldBackupIsDeletedUnlessANewOneWasWritten()
    {
        for (var i = 0; i < 10; i++)
        {
            WriteLibrary(i.ToString(CultureInfo.InvariantCulture));
            Run();
            _clock.Advance(TimeSpan.FromDays(1));
        }

        var before = BackupFiles();
        WriteLibrary("new");
        using (new FileStream(Path.Combine(_backups, "backup.tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Run();
        }

        Assert.Equal(before, BackupFiles().Where(name => name != "backup.tmp"));
        Assert.Contains(_log, line => line.StartsWith("No backup could be made", StringComparison.Ordinal));

        // What a start that was killed left is no obstacle, and gone afterwards.
        Run();
        Assert.Equal(10, BackupFiles().Length);
        Assert.DoesNotContain("backup.tmp", BackupFiles());
        Assert.DoesNotContain(before[0], BackupFiles());
    }

    [Fact]
    public void ALibraryThatIsMissingIsBackedUpAsItWillBeLoaded()
    {
        WriteLibrary("A");
        File.Move(_library, _library + ".bak");

        Run();

        Assert.Equal(1, Assert.Single(Store().List()).Sounds);
    }

    [Fact]
    public void AFailureNeverStopsTheStart()
    {
        WriteLibrary("A");
        File.WriteAllText(_backups, "a file where the folder should be");

        Assert.Equal(new(), Run());

        File.Delete(_backups);
        using (new FileStream(_library, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(new(), Run());
        }

        Assert.Equal(2, _log.Count);
        Assert.All(_log, line => Assert.DoesNotContain(_directory.Path, line, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task VoicesAreInNoBackupAndARestoreLeavesThemAlone()
    {
        var paths = new AppPaths(_directory.Combine("Program"), _directory.Combine("AppData"), _directory.Combine("LocalAppData"), "App", _ => false);
        foreach (var folder in new[] { paths.LibraryDirectory, paths.SettingsDirectory, _directory.Combine("Source") })
        {
            Directory.CreateDirectory(folder);
        }

        await File.WriteAllTextAsync(paths.SettingsFilePath, """{ "future": 1 }""", _cancellationToken);
        var source = _directory.Combine(Path.Combine("Source", "Anna.pth"));
        await File.WriteAllBytesAsync(source, new byte[2 << 20], _cancellationToken);
        var voices = new VoiceLibrary(paths.VoicesDirectory, _log.Add);
        var voice = await voices.AddAsync(VoiceFinder.FromFile(source)!, null, _cancellationToken);
        var store = new BackupStore(paths.LibraryDirectory, paths.SettingsFilePath, _clock, _log.Add);
        store.RunAtStart(Version);

        var backup = Assert.Single(store.List());
        var file = Assert.Single(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(paths.LibraryDirectory)!, BackupStore.FolderName)));
        using (var archive = ZipFile.OpenRead(file))
        {
            Assert.Equal(["backup.json", "settings.json"], archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        }

        // Changed after the backup, which does not matter to a restore.
        voices.Rename(voice.Id, "Bella");
        await File.WriteAllTextAsync(paths.SettingsFilePath, "{}", _cancellationToken);
        Assert.Null(store.RequestRestore(backup, BackupParts.Settings));
        Assert.Equal(RestoreOutcome.Restored, store.RunAtStart(Version).Restore);
        Assert.Equal(voice with { Name = "Bella" }, Assert.Single(voices.Load()));
        Assert.Equal(2 << 20, new FileInfo(voice.Model).Length);
    }

    // ---- Files that backups need ----

    [Fact]
    public async Task ASoundsFileAndPictureStayUntilTheLastBackupThatNamesThemIsGone()
    {
        var (media, image) = await AddAndRemoveSoundAsync(Run);

        // Neither the library nor the copy of its previous save names them any more.
        for (var i = 0; i < 2; i++)
        {
            await using var library = await OpenLibraryAsync();
            Assert.Equal(0, library.OpenReport.DeletedMediaFiles);
            Assert.True(File.Exists(media));
            Assert.True(File.Exists(image));
            Assert.Equal(new FileInfo(media).Length + new FileInfo(image).Length, Store().MeasureFilesOnlyBackupsNeed(library));
        }

        Store().DeleteAll();

        Assert.Empty(BackupFiles());
        await using var last = await OpenLibraryAsync();
        Assert.Equal(2, last.OpenReport.DeletedMediaFiles);
        Assert.False(File.Exists(media));
        Assert.False(File.Exists(image));
        Assert.Equal(0, Store().MeasureFilesOnlyBackupsNeed(last));
    }

    [Theory]
    [InlineData("no zip")]
    [InlineData("changed content")]
    [InlineData("newer format")]
    [InlineData("newer library")]
    [InlineData("damaged library")]
    [InlineData("sound without file")]
    [InlineData("locked")]
    [InlineData("no folder")]
    public async Task WhenABackupCannotBeReadEveryFileStays(string how)
    {
        // The backup that names the file is replaced by one of which only something else is known.
        var (media, image) = await AddAndRemoveSoundAsync(Run);
        var path = Path.Combine(_backups, Assert.Single(BackupFiles()));
        FileStream? holder = null;
        switch (how)
        {
            case "no zip":
                await File.WriteAllTextAsync(path, "x", _cancellationToken);
                break;
            case "changed content":
                Rewrite(path, (name, content) => name == "library.json" ? content.Replace('a', 'b') : content);
                break;
            case "newer format":
                Rewrite(path, (_, content) => content.Replace("\"format\": 1", "\"format\": 2", StringComparison.Ordinal));
                break;
            case "newer library":
                WriteBackup(path, """{ "schemaVersion": 2, "sounds": [], "boards": [] }""");
                break;
            case "damaged library":
                WriteBackup(path, "not json");
                break;
            case "sound without file":
                WriteBackup(path, $$"""{ "schemaVersion": 1, "sounds": [ { "id": "{{Guid.NewGuid()}}", "name": "A" } ], "boards": [] }""");
                break;
            case "locked":
                holder = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                break;
            case "no folder":
                // A name for the folder that cannot be listed as one.
                Directory.Delete(_backups, recursive: true);
                await File.WriteAllTextAsync(_backups, "x", _cancellationToken);
                break;
        }

        await using (holder)
        {
            await using var library = await OpenLibraryAsync();
            Assert.Equal(0, library.OpenReport.DeletedMediaFiles);
            Assert.Null(Store().MeasureFilesOnlyBackupsNeed(library));
        }

        Assert.True(File.Exists(media));
        Assert.True(File.Exists(image));
    }

    [Theory]
    [InlineData("keep this.zip")]
    [InlineData("20261222T100000Z-keep.zip")]
    public async Task ARenamedBackupStaysAndStillProtectsItsFiles(string name)
    {
        var (media, _) = await AddAndRemoveSoundAsync(Run);
        File.Move(Path.Combine(_backups, Assert.Single(BackupFiles())), Path.Combine(_backups, name));
        Assert.Empty(Store().List());
        Store().DeleteAll();

        await using var library = await OpenLibraryAsync();

        Assert.True(File.Exists(media));
        Assert.Equal([name], BackupFiles());
    }

    [Fact]
    public async Task AFileThatABackupMissesDoesNotKeepOthers()
    {
        var (media, _) = await AddAndRemoveSoundAsync(Run);
        File.Delete(media);
        var orphan = Path.Combine(Path.GetDirectoryName(media)!, new string('0', 64) + ".mp3");
        await File.WriteAllTextAsync(orphan, "x", _cancellationToken);

        await using var library = await OpenLibraryAsync();

        Assert.False(File.Exists(orphan));
    }

    // ---- Restoring ----

    [Theory]
    [InlineData(BackupParts.Library)]
    [InlineData(BackupParts.Settings)]
    [InlineData(BackupParts.Library | BackupParts.Settings)]
    public void ARestoreBringsBackWhatWasAskedForAndBacksUpWhatWasThere(BackupParts parts)
    {
        var (backup, before) = MakeBackupAndChange();
        Assert.Null(Store().RequestRestore(backup, parts));

        // Nothing happens before the next start.
        Assert.Equal(before, State());
        var report = Run();

        Assert.Equal(new(RestoreOutcome.Restored, parts, backup.CreatedUtc), report);
        AssertRestored(parts, before);
        Assert.Equal(new(), Run());
        AssertRestored(parts, before);
    }

    [Theory]
    [InlineData(BackupParts.Library)]
    [InlineData(BackupParts.Settings)]
    [InlineData(BackupParts.Library | BackupParts.Settings)]
    public void ARestoreThatIsInterruptedAnywhereEndsTheSame(BackupParts parts)
    {
        var count = 0;
        for (var stopAt = 0; ; stopAt++)
        {
            Reset();
            var (backup, before) = MakeBackupAndChange();
            Assert.Null(Store().RequestRestore(backup, parts));

            // The process ends at one step, and at the next start at the one after it, and so on.
            var isInterrupted = false;
            for (var start = stopAt; start < stopAt + 3; start++)
            {
                isInterrupted |= Interrupt(start);
                _clock.Advance(TimeSpan.FromMinutes(1));
            }

            if (!isInterrupted)
            {
                break;
            }

            count++;
            Run();
            AssertRestored(parts, before);
        }

        // Writing and naming the backup, writing and placing each file, and deleting the request.
        Assert.Equal(parts == (BackupParts.Library | BackupParts.Settings) ? 7 : 5, count);
    }

    [Fact]
    public void ARequestThatCouldNotBeDeletedCostsNoLaterChange()
    {
        var (backup, _) = MakeBackupAndChange();
        Store().RequestRestore(backup, BackupParts.Library);
        var request = File.ReadAllBytes(Path.Combine(_backups, "restore.json"));
        Run();
        File.WriteAllBytes(Path.Combine(_backups, "restore.json"), request);
        WriteLibrary("made after the restore");
        var later = File.ReadAllBytes(_library);
        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Null(Run().Restore);

        Assert.Equal(later, File.ReadAllBytes(_library));
        Assert.False(File.Exists(Path.Combine(_backups, "restore.json")));
    }

    [Fact]
    public void ARestoreThatIsInterruptedAndThenFailsIsUndoneCompletely()
    {
        var (backup, before) = MakeBackupAndChange();
        Assert.Null(Store().RequestRestore(backup, BackupParts.Library | BackupParts.Settings));

        // Writing and naming the backup, writing both files, and placing the library.
        Assert.True(Interrupt(5));
        Assert.NotEqual(before.Library, State().Library);
        using (new FileStream(_settings, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(RestoreOutcome.Failed, Run().Restore);
        }

        Assert.Equal(before, State());
    }

    [Fact]
    public void RestoringAgainAndAgainKeepsFiveOfThoseBackups()
    {
        var (backup, _) = MakeBackupAndChange();
        for (var i = 0; i < 8; i++)
        {
            Assert.Null(Store().RequestRestore(backup, BackupParts.Library));
            Assert.Equal(RestoreOutcome.Restored, Run().Restore);
            WriteLibrary(i.ToString(CultureInfo.InvariantCulture));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(5, Store().List().Count(made => made.Reason == BackupReason.Restore));
        Assert.Contains(backup, Store().List());
    }

    [Fact]
    public void RestoredSettingsNeverOpenTheMicrophoneNorChangeTheUpdateChoices()
    {
        var restored = new AppSettings
        {
            LowImpactMode = true,
            Updates = new() { Mode = UpdateMode.Notify, Channel = UpdateChannel.Beta },
            Audio = new()
            {
                Me = new() { DeviceId = "me" },
                Microphone = new() { DeviceId = "mic" },
                VoiceSource = VoiceSourceChoice.Microphone,
                AllowedFeedbackPair = new() { OthersDeviceId = "a", MicrophoneDeviceId = "b" },
                Channels = new() { Microphone = new() { Muted = false, Level = 0.5 } },
            },
            Profiles = new() { Chosen = "x", Output = new() { Before = "speakers", To = "headset" } },
        };
        WriteSettings(restored);
        Run();
        var now = new AppSettings
        {
            Updates = new() { Mode = UpdateMode.Off, LastCheckUtc = _clock.GetUtcNow() },
            Profiles = new() { Output = new() { Before = "screen", To = "headset" } },
        };
        WriteSettings(now);

        Store().RequestRestore(Assert.Single(Store().List()), BackupParts.Settings);
        Run();

        var settings = JsonSerializer.Deserialize(File.ReadAllBytes(_settings), SettingsJsonContext.Default.AppSettings)!;
        Assert.Equal(
            restored with
            {
                Updates = now.Updates,
                Profiles = restored.Profiles with { Output = now.Profiles.Output },
                Audio = restored.Audio with
                {
                    VoiceSource = VoiceSourceChoice.None,
                    AllowedFeedbackPair = null,
                    Channels = restored.Audio.Channels with { Microphone = new() { Muted = true, Level = 0.5 } },
                },
            },
            settings);
    }

    [Theory]
    [InlineData("not json")] // may have turned them off
    [InlineData(null)]
    public void WithoutReadableSettingsARestoreBringsNoPermissionToCheckForUpdates(string? present)
    {
        WriteSettings(new() { Updates = new() { Mode = UpdateMode.Automatic } });
        Run();
        File.Delete(_settings);
        if (present is not null)
        {
            File.WriteAllText(_settings, present);
        }

        Store().RequestRestore(Assert.Single(Store().List()), BackupParts.Settings);

        Assert.Equal(RestoreOutcome.Restored, Run().Restore);
        Assert.Null(JsonSerializer.Deserialize(File.ReadAllBytes(_settings), SettingsJsonContext.Default.AppSettings)!.Updates.Mode);
    }

    [Theory]
    [InlineData("damaged request")]
    [InlineData("empty request")]
    [InlineData("request without a name")]
    [InlineData("request for a file elsewhere")]
    [InlineData("backup gone")]
    [InlineData("backup damaged")]
    [InlineData("backup without settings")]
    [InlineData("library in the backup is newer")]
    [InlineData("library now is newer")]
    [InlineData("no backup possible")]
    [InlineData("library open elsewhere")]
    [InlineData("library cannot be replaced")]
    [InlineData("settings cannot be replaced")]
    public void ARestoreThatIsNotPossibleChangesNothingAndIsNotTriedAgain(string how)
    {
        var (backup, _) = MakeBackupAndChange();
        var request = Path.Combine(_backups, "restore.json");
        var path = Path.Combine(_backups, backup.FileName);
        Assert.Null(Store().RequestRestore(backup, BackupParts.Library | BackupParts.Settings));
        FileStream? holder = null;
        var expected = RestoreOutcome.BackupUnusable;
        switch (how)
        {
            case "damaged request":
                File.WriteAllText(request, "{");
                break;
            case "empty request":
                File.WriteAllText(request, "null");
                break;
            case "request without a name":
                File.WriteAllText(request, """{ "library": true }""");
                break;
            case "request for a file elsewhere":
                File.Copy(path, _directory.Combine("20261222T100000Z-daily.zip"));
                File.WriteAllText(request, """{ "library": true, "backup": "../../20261222T100000Z-daily.zip" }""");
                break;
            case "backup gone":
                File.Delete(path);
                break;
            case "backup damaged":
                File.WriteAllText(path, "x");
                break;
            case "backup without settings":
                WriteBackup(path, """{ "schemaVersion": 1, "sounds": [], "boards": [] }""");
                break;
            case "library in the backup is newer":
                WriteBackup(path, """{ "schemaVersion": 3, "minimumWriterVersion": 3, "sounds": { "a": 1 } }""");
                expected = RestoreOutcome.BackupIsNewer;
                break;
            case "library now is newer":
                File.WriteAllText(_library, """{ "schemaVersion": 3, "minimumWriterVersion": 3, "sounds": { "a": 1 } }""");
                expected = RestoreOutcome.LibraryIsNewer;
                break;
            case "no backup possible":
                holder = new(Path.Combine(_backups, "backup.tmp"), FileMode.Create, FileAccess.Write, FileShare.None);
                expected = RestoreOutcome.PresentStateNotSaved;
                break;
            case "library open elsewhere":
                holder = new(Path.Combine(Path.GetDirectoryName(_library)!, "library.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                expected = RestoreOutcome.Failed;
                break;
            case "library cannot be replaced":
                holder = new(_library, FileMode.Open, FileAccess.Read, FileShare.Read);
                expected = RestoreOutcome.Failed;
                break;
            case "settings cannot be replaced":
                // The library has its new content by then.
                holder = new(_settings, FileMode.Open, FileAccess.Read, FileShare.Read);
                expected = RestoreOutcome.Failed;
                break;
        }

        var before = State();
        using (holder)
        {
            Assert.Equal(expected, Run().Restore);
        }

        Assert.Equal(before, State());
        Assert.False(File.Exists(request));
        Assert.Equal(new(), Run());
        Assert.Equal(before, State());
        Assert.Empty(Directory.GetFiles(_directory.Path, "*.restore.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void ARestoreIsRefusedBeforeTheProgramStartsAgain()
    {
        var (backup, before) = MakeBackupAndChange();
        var path = Path.Combine(_backups, backup.FileName);

        Assert.Equal(RestoreOutcome.BackupUnusable, Store().RequestRestore(backup, BackupParts.None));
        File.WriteAllText(_library, """{ "schemaVersion": 3, "minimumWriterVersion": 3 }""");
        Assert.Equal(RestoreOutcome.LibraryIsNewer, Store().RequestRestore(backup, BackupParts.Library));
        WriteBackup(path, """{ "schemaVersion": 3, "minimumWriterVersion": 3 }""");
        Assert.Equal(RestoreOutcome.BackupIsNewer, Store().RequestRestore(backup, BackupParts.Library));
        File.WriteAllText(path, "x");
        Assert.Equal(RestoreOutcome.BackupUnusable, Store().RequestRestore(backup, BackupParts.Library));
        Assert.False(Assert.Single(Store().List()).IsReadable);
        File.Delete(path);
        Assert.Equal(RestoreOutcome.BackupUnusable, Store().RequestRestore(backup, BackupParts.Library));

        Assert.False(File.Exists(Path.Combine(_backups, "restore.json")));
        Assert.Equal(before.Settings, State().Settings);
    }

    [Fact]
    public async Task ARestoredSoundPlaysAgain()
    {
        // Removed, and gone from the copy of the previous save too.
        var (media, _) = await AddAndRemoveSoundAsync(Run);
        await using (await OpenLibraryAsync())
        {
        }

        Store().RequestRestore(Assert.Single(Store().List()), BackupParts.Library);
        Run();
        await using var library = await OpenLibraryAsync();

        var sound = Assert.Single(library.Snapshot.Sounds);
        Assert.Equal(DocumentLoadOutcome.Loaded, library.OpenReport.Outcome);
        Assert.Equal(MediaState.Available, library.GetMediaState(sound.Id));
        Assert.NotNull(await library.Images.ReadAsync(sound.Image!, _cancellationToken));
        Assert.True(File.Exists(media));
    }

    private sealed class ProcessEndedException : Exception;

    private BackupStore Store() => new(Path.GetDirectoryName(_library)!, _settings, _clock, _log.Add);

    private BackupStartReport Run() => Run(Version);

    private BackupStartReport Run(string version) => Store().RunAtStart(version);

    // Returns whether the start got that far.
    private bool Interrupt(int stopAt)
    {
        var step = 0;
        var store = Store();
        store.BeforeStep = _ =>
        {
            if (step++ == stopAt)
            {
                throw new ProcessEndedException();
            }
        };
        try
        {
            store.RunAtStartCore(Version);
            return false;
        }
        catch (ProcessEndedException)
        {
            return true;
        }
    }

    private void Reset()
    {
        foreach (var path in Directory.GetFiles(_directory.Path, "*", SearchOption.AllDirectories))
        {
            File.Delete(path);
        }
    }

    // A backup of the first state, and then other files.
    private (Backup Backup, (string Library, string Settings) Before) MakeBackupAndChange()
    {
        WriteLibrary("old");
        WriteSettings(new() { LowImpactMode = true });
        Run();
        var backup = Assert.Single(Store().List());
        _clock.Advance(TimeSpan.FromMinutes(1));
        WriteLibrary("new", "newer");
        WriteSettings(new() { CloseToTray = true, Updates = new() { Mode = UpdateMode.Off } });
        return (backup, State());
    }

    private void AssertRestored(BackupParts parts, (string Library, string Settings) before)
    {
        var (library, settings) = State();
        Assert.Equal(parts.HasFlag(BackupParts.Library), library != before.Library);
        Assert.Equal(parts.HasFlag(BackupParts.Library), library.Contains("\"old\"", StringComparison.Ordinal));
        Assert.Equal(parts.HasFlag(BackupParts.Settings), settings != before.Settings);
        Assert.Equal(parts.HasFlag(BackupParts.Settings), settings.Contains("\"lowImpactMode\": true", StringComparison.Ordinal));

        // The first backup, and one of what was there.
        var backups = Store().List();
        Assert.Equal([BackupReason.Restore, BackupReason.Daily], backups.Select(backup => backup.Reason));
        Assert.All(backups, backup => Assert.True(backup.IsReadable));
        Assert.Equal(before, (Text(backups[0], "library.json"), Text(backups[0], "settings.json")));

        // Nothing else is left.
        Assert.Equal(4, Directory.GetFiles(_directory.Path, "*", SearchOption.AllDirectories).Length);
    }

    private (string Library, string Settings) State() => (File.ReadAllText(_library), File.ReadAllText(_settings));

    private void WriteLibrary(params string[] sounds) => File.WriteAllBytes(
        _library,
        JsonSerializer.SerializeToUtf8Bytes(
            new() { Sounds = [.. sounds.Select(name => new Sound { Id = SoundId.New(), Name = name })] },
            LibraryJson.Context.LibraryDocument));

    private void WriteSettings(AppSettings settings) =>
        File.WriteAllBytes(_settings, JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJsonContext.Default.AppSettings));

    private string[] BackupFiles() => Directory.Exists(_backups)
        ? [.. Directory.GetFiles(_backups).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)]
        : [];

    private string Text(Backup backup, string name) => System.Text.Encoding.UTF8.GetString(Read(backup, name));

    private byte[] Read(Backup backup, string name)
    {
        using var archive = ZipFile.OpenRead(Path.Combine(_backups, backup.FileName));
        using var stream = archive.GetEntry(name)!.Open();
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }

    private static void Rewrite(string path, Func<string, string, string> change)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        foreach (var entry in archive.Entries.ToList())
        {
            string content;
            using (var reader = new StreamReader(entry.Open()))
            {
                content = reader.ReadToEnd();
            }

            var name = entry.FullName;
            entry.Delete();
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(change(name, content));
        }
    }

    private static void WriteBackup(string path, string library) =>
        new BackupFile(new() { Reason = "daily", AppVersion = Version }, System.Text.Encoding.UTF8.GetBytes(library), Settings: null).Write(path);

    private Task<SoundLibrary> OpenLibraryAsync() => SoundLibrary.OpenAsync(Path.GetDirectoryName(_library)!, _clock, cancellationToken: _cancellationToken);

    // Leaves a library without the sound, and a previous save without it.
    private async Task<(string Media, string Image)> AddAndRemoveSoundAsync(Func<BackupStartReport> backUp)
    {
        var source = _directory.Combine("horn.mp3");
        await File.WriteAllTextAsync(source, "horn", _cancellationToken);
        Sound sound;
        await using (var library = await OpenLibraryAsync())
        {
            using var stored = await library.Media.StoreAsync(source, _cancellationToken);
            sound = library.AddSound(stored);
            using var image = await library.Images.StoreAsync(Packs.SoundPackTests.Png(4, 4), _cancellationToken);
            library.SetSoundLook(sound.Id, null, null, image.Image);
            sound = library.Snapshot.Sounds[0];
        }

        backUp();
        await using (var library = await OpenLibraryAsync())
        {
            library.RemoveSounds([sound.Id]);
            await library.FlushAsync(_cancellationToken);
            library.AddBoard();
        }

        var folder = Path.GetDirectoryName(_library)!;
        return (Path.Combine(folder, "Media", sound.Media!.FileName), Path.Combine(folder, "Images", sound.Image!.FileName));
    }
}
