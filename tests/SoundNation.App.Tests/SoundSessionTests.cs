using System.Collections.Concurrent;
using System.Security.Cryptography;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Audio.Import;
using SoundNation.Core.Library;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class SoundSessionTests
{
    [AvaloniaFact]
    public async Task TheLibraryOpensInTheBackground()
    {
        using var app = new TestApp();
        var session = app.Services.Session;
        Assert.Null(session.Library);
        Assert.Empty(session.Snapshot.Sounds);

        app.Services.Start();
        Assert.Equal(SessionState.Opening, session.State);
        Assert.NotNull(session.EditObstacle);
        Assert.False(session.TryEdit(_ => Assert.Fail("It is not open.")));
        await TestApp.WaitUntilAsync(() => session.State != SessionState.Opening);

        Assert.Equal(SessionState.Ready, session.State);
        Assert.Null(session.EditObstacle);
        Assert.Null(session.OpenNote);
        Assert.NotNull(session.Library);
    }

    [AvaloniaFact]
    public async Task ManyChangesAreOneLookOnTheUIThread()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var changes = 0;
        app.Services.Session.LibraryChanged += (_, _) =>
        {
            Assert.True(Dispatcher.UIThread.CheckAccess());
            changes++;
        };

        app.Services.Session.TryEdit(library =>
        {
            for (var i = 0; i < 20; i++)
            {
                library.AddBoard($"Board {i}");
            }
        });
        Assert.Equal(0, changes);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, changes);
        Assert.Equal(20, app.Services.Session.Snapshot.Boards.Length);

        await Task.Run(() => app.Services.Session.Library!.AddBoard("From elsewhere"), TestContext.Current.CancellationToken);
        await TestApp.WaitUntilAsync(() => changes == 2);
    }

    [AvaloniaFact]
    public async Task ALibraryThatIsOpenElsewhereCanBePlayedButNotChanged()
    {
        using var app = new TestApp();
        await using var other = await SoundLibrary.OpenAsync(app.Services.Paths.LibraryDirectory, cancellationToken: TestContext.Current.CancellationToken);
        await app.StartAsync();

        var session = app.Services.Session;
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Contains("Another copy", session.EditObstacle, StringComparison.Ordinal);
        Assert.False(session.TryEdit(_ => Assert.Fail("It is read-only.")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ImportAsync(["a.wav"], cancellationToken: TestContext.Current.CancellationToken));
    }

    [AvaloniaFact]
    public async Task AFailureIsToldAndCanBeTriedAgain()
    {
        using var app = new TestApp();
        var file = Path.Combine(app.Services.Paths.LibraryDirectory, "library.json");
        Directory.CreateDirectory(app.Services.Paths.LibraryDirectory);

        // As when a virus scanner or a backup holds the file.
        var held = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        await app.StartAsync();
        var session = app.Services.Session;
        Assert.Equal(SessionState.Failed, session.State);
        Assert.NotNull(session.Failure);
        Assert.Equal(session.Failure, session.EditObstacle);

        await held.DisposeAsync();
        File.Delete(file);
        session.Open();
        await TestApp.WaitUntilAsync(() => session.State != SessionState.Opening);
        Assert.Equal(SessionState.Ready, session.State);
        Assert.Null(session.Failure);
    }

    [AvaloniaFact]
    public async Task ADamagedFileIsTold()
    {
        using var app = new TestApp();
        await app.StartAsync();
        app.Services.Session.TryEdit(library => library.AddBoard("Lost"));
        app.Quit();
        foreach (var file in Directory.EnumerateFiles(app.Services.Paths.LibraryDirectory, "library.json*"))
        {
            await File.WriteAllTextAsync(file, "not json", TestContext.Current.CancellationToken);
        }

        using var next = new TestApp(directory: app.Directory);
        await next.StartAsync();
        Assert.Contains("could not be read", next.Services.Session.OpenNote, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task QuittingSavesTheLibraryAndStopsTheEngineWithoutTheUIThread()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Airhorn");
        app.Services.Playback.Play(sounds[0]);
        app.Services.Session.TryEdit(library => library.RenameSound(sounds[0], "Horn"));
        app.Services.Audio.SetLevel(EngineChannel.Sounds, 0.25);

        // It blocks the UI thread, so if anything needed that thread, only the limit would end it.
        var started = Environment.TickCount64;
        app.Quit(TimeSpan.FromSeconds(20));

        Assert.InRange(Environment.TickCount64 - started, 0, 10_000);
        Assert.True(app.Engine.IsDisposed);
        Assert.Contains("StopAll", app.Engine.Calls);
        Assert.Equal(0.25f, app.Store.Stored.Audio.SoundsMix.Level);
        Assert.DoesNotContain(app.LogLines, line => line.Contains("Quitting", StringComparison.Ordinal) || line.Contains("Closing", StringComparison.Ordinal));
        await using var library = await SoundLibrary.OpenAsync(app.Services.Paths.LibraryDirectory, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Horn", Assert.Single(library.Snapshot.Sounds).Name);
        Assert.Equal(LibraryReadOnlyReason.None, library.ReadOnlyReason);
    }

    [AvaloniaFact]
    public async Task QuittingDoesNotWaitForAnEngineThatHangs()
    {
        using var app = new TestApp();
        await app.StartAsync();
        app.Services.Session.TryEdit(library => library.AddBoard("Kept"));
        app.Engine.HoldDispose = new();

        app.Quit(TimeSpan.FromSeconds(1));

        Assert.Contains(app.LogLines, line => line.Contains("the audio engine", StringComparison.Ordinal));

        // The hanging step did not hold up the library.
        await using var library = await SoundLibrary.OpenAsync(app.Services.Paths.LibraryDirectory, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Kept", Assert.Single(library.Snapshot.Boards).Name);
        app.Engine.HoldDispose.SetResult();
    }

    [AvaloniaFact]
    public async Task QuittingCancelsAnImport()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var folder = Path.Combine(app.Directory, "many");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 400; i++)
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, $"{i}.wav"), new byte[64], TestContext.Current.CancellationToken);
        }

        var import = app.Services.Session.ImportAsync([folder], cancellationToken: TestContext.Current.CancellationToken);
        app.Quit();

        Assert.DoesNotContain(app.LogLines, line => line.Contains("did not wait", StringComparison.Ordinal));
        await Task.WhenAny(import);
        Assert.True(import.IsCompleted);
        _ = import.Exception;
    }

    [AvaloniaFact]
    public void QuittingWhileTheLibraryIsStillBeingOpenedEnds()
    {
        using var app = new TestApp();
        app.Services.Start();

        app.Quit();

        Assert.DoesNotContain(app.LogLines, line => line.Contains("did not wait", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task OtherStepsOfQuittingRunTooAndAFailureIsLogged()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var ran = false;

        app.Services.Quit(TimeSpan.FromSeconds(5), ("one", () => ran = true), ("two", () => throw new IOException("Broken.")));

        Assert.True(ran);
        Assert.Contains(app.LogLines, line => line.Contains("two", StringComparison.Ordinal) && line.Contains("IOException", StringComparison.Ordinal) && !line.Contains("Broken.", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task TheSoundsOfTheBoardThatAProfileOpensAreLoadedFirst()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("A", "B", "C", "D", "E");
        var board = app.Services.Session.Library!.AddBoard("One").Id;
        app.Services.Session.Library.AddToBoard(board, sounds[4]);
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Board, isOwn: true);
        profiles.Choose(id);
        app.Settings.Save(settings => settings with { Window = settings.Window with { LastBoard = board.ToString() } });
        profiles.Choose(null);
        var last = app.Services.Session.Library.Snapshot.Sounds.Single(sound => sound.Id == sounds[4]).Media!.Sha256;
        app.Quit();

        // The first two are being decoded when the profile goes on.
        using var release = new ManualResetEventSlim();
        var started = new ConcurrentQueue<string>();
        using var again = new TestApp(store: app.Store, directory: app.Directory, decoders: MediaDecoders.InThisProcess((file, name, options, token) =>
        {
            started.Enqueue(Convert.ToHexStringLower(SHA256.HashData(file)));
            file.Position = 0;
            release.Wait(TimeSpan.FromSeconds(20), token);
            return new SoundFileDecoder().Decode(file, name, options, token);
        }));
        await again.StartAsync();
        await TestApp.WaitUntilAsync(() => started.Count == 2);
        again.Services.Profiles.Choose(id);
        release.Set();
        await TestApp.WaitUntilAsync(() => started.Count == 5);

        // Two begin at the same moment.
        Assert.Contains(last, started.Skip(2).Take(2), StringComparer.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task TheSettingsForSoundsReachThePlayerAndTheCache()
    {
        using var app = new TestApp();
        await app.StartAsync();

        var sounds = new SoundSettings { MemoryBudgetMb = 256 };
        app.Settings.Save(settings => settings with { Sounds = sounds });

        Assert.Equal(sounds.EffectiveMemoryBudgetBytes, app.Services.Session.Cache!.MemoryBudgetBytes);
        Assert.Equal(sounds, app.Services.Session.Player!.Settings);
    }
}
