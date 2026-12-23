using Avalonia.Headless.XUnit;
using SoundNation.App.Settings;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;

namespace SoundNation.App.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task AChangeIsSavedAndReadBackAtTheNextStart()
    {
        var path = _directory.Combine(Path.Combine("SoundNation", "settings.json"));
        using (var firstStore = new JsonSettingsStore(path))
        {
            var first = SettingsService.Load(firstStore);
            await first.UpdateAsync(settings => settings with { CloseToTray = true, LowImpactMode = true });
        }

        using var secondStore = new JsonSettingsStore(path);
        var second = SettingsService.Load(secondStore);

        Assert.True(second.AtStartup.CloseToTray);
        Assert.True(second.AtStartup.LowImpactMode);
        Assert.Equal(second.AtStartup, second.Current);
    }

    [Fact]
    public void AMissingFileGivesTheDefaults()
    {
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));
        var settings = SettingsService.Load(store);

        Assert.Equal(new AppSettings(), settings.Current);
        Assert.False(File.Exists(_directory.Combine("settings.json")));
    }

    [Fact]
    public async Task AChangeSavedThroughTheSameStoreInBetweenIsKept()
    {
        // The updater shares the store and records its checks in the background; a change made on the
        // Settings page afterwards must not put back the time it had when the app started.
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));
        var settings = SettingsService.Load(store);
        var checkedAt = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        await store.UpdateAsync(stored => stored with { Updates = stored.Updates with { LastCheckUtc = checkedAt } }, TestContext.Current.CancellationToken);

        await settings.UpdateAsync(current => current with { CloseToTray = true });

        var saved = await store.LoadAsync(TestContext.Current.CancellationToken);
        Assert.True(saved.CloseToTray);
        Assert.Equal(checkedAt, saved.Updates.LastCheckUtc);
    }

    [AvaloniaFact]
    public async Task AResetDuringTheRunTakesBackThePermissionToCheckForUpdatesAtOnce()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(new AppSettings { LowImpactMode = true, Updates = new() { Mode = UpdateMode.Automatic } }, TestContext.Current.CancellationToken);
        var settings = SettingsService.Load(store);
        var changes = 0;
        settings.Changed += (_, _) => changes++;

        // Broken by hand; the updater finds it when it saves the time of a check, on its own thread.
        await File.WriteAllTextAsync(path, "broken", TestContext.Current.CancellationToken);
        var modeAfterSave = await Task.Run(async () =>
        {
            await store.UpdateAsync(stored => stored with { Updates = stored.Updates with { LastCheckUtc = DateTimeOffset.UnixEpoch } });
            return settings.Current.Updates.Mode;
        });

        Assert.Null(modeAfterSave);
        Assert.True(settings.Current.LowImpactMode);
        await TestApp.WaitUntilAsync(() => changes == 1);
    }

    // By a change of the app's own, or by the updater, which finds it on its own thread before the next change.
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AfterAResetDuringTheRunTheFileHasAllAgainThatTheAppRunsWith(bool isFoundByTheUpdater, bool isDeleted)
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(
            new AppSettings
            {
                LowImpactMode = true,
                Updates = new() { Mode = UpdateMode.Automatic },
                Profiles = new() { Items = [new() { Id = "game", OwnVolumes = true }] },
            },
            TestContext.Current.CancellationToken);
        var settings = SettingsService.Load(store);
        if (isDeleted)
        {
            File.Delete(path);
        }
        else
        {
            await File.WriteAllTextAsync(path, "broken", TestContext.Current.CancellationToken);
        }

        if (isFoundByTheUpdater)
        {
            await store.UpdateAsync(stored => stored with { Updates = stored.Updates with { LastCheckUtc = DateTimeOffset.UnixEpoch } }, TestContext.Current.CancellationToken);
        }

        // Each of them means nothing without the one before, or without the profile. So the first save has all of it at once.
        await settings.UpdateAsync(current => ProfileSwitch.Choose(current, "game"));
        Assert.Equal("game", (await store.LoadAsync(TestContext.Current.CancellationToken)).Profiles.Active);
        settings.Save(current => current with { Mixer = current.Mixer.With(MixerChannel.Chat, new(10, IsMuted: false)) });
        settings.Save(current => ProfileSwitch.Choose(current, null));
        await settings.FlushAsync();

        var saved = await store.LoadAsync(TestContext.Current.CancellationToken);
        Assert.True(saved.LowImpactMode);
        Assert.Equal((100, 100), (settings.Current.Mixer.Chat.Mix.Percent, saved.Mixer.Chat.Mix.Percent));
        Assert.Equal(10, Assert.Single(saved.Profiles.Items).Parts.Volumes?.Mixer.Chat.Percent);
        Assert.Null(saved.Updates.Mode);
        Assert.Equal(isFoundByTheUpdater ? DateTimeOffset.UnixEpoch : null, saved.Updates.LastCheckUtc);

        // And from then on only what is changed, as before.
        await store.UpdateAsync(stored => stored with { LowImpactMode = false }, TestContext.Current.CancellationToken);
        await settings.UpdateAsync(current => current with { CloseToTray = true });
        saved = await store.LoadAsync(TestContext.Current.CancellationToken);
        Assert.True(saved is { LowImpactMode: false, CloseToTray: true });
    }

    // Such as from a backup, after a start without a file or after one that was broken. What tells it is its content, not its time.
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AFileThatSomebodyPutsThereWhileTheAppRunsIsKept(bool wasBroken, bool isSameTime)
    {
        var path = _directory.Combine("settings.json");
        if (wasBroken)
        {
            await File.WriteAllTextAsync(path, "broken", TestContext.Current.CancellationToken);
        }

        using var store = new JsonSettingsStore(path);
        var settings = SettingsService.Load(store);
        using (var other = new JsonSettingsStore(_directory.Combine("backup.json")))
        {
            await other.SaveAsync(new AppSettings { LowImpactMode = true }, TestContext.Current.CancellationToken);
        }

        if (isSameTime)
        {
            File.SetLastWriteTimeUtc(_directory.Combine("backup.json"), File.GetLastWriteTimeUtc(path));
        }

        File.Move(_directory.Combine("backup.json"), path, overwrite: true);
        await settings.UpdateAsync(current => current with { CloseToTray = true });
        Assert.True(await store.LoadAsync(TestContext.Current.CancellationToken) is { LowImpactMode: true, CloseToTray: true });
    }

    [AvaloniaFact]
    public async Task AResetFileThatOnlyGotAnotherTimeIsNoFileOfSomebody()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(new AppSettings { LowImpactMode = true }, TestContext.Current.CancellationToken);
        var settings = SettingsService.Load(store);
        await File.WriteAllTextAsync(path, "broken", TestContext.Current.CancellationToken);
        await store.LoadAsync(TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-1));

        await settings.UpdateAsync(current => current with { CloseToTray = true });
        Assert.True(await store.LoadAsync(TestContext.Current.CancellationToken) is { LowImpactMode: true, CloseToTray: true });
    }

    [AvaloniaFact]
    public async Task IfTheFirstSaveAfterAResetFailsTheNextOneHasAll()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(new AppSettings { LowImpactMode = true }, TestContext.Current.CancellationToken);
        var settings = SettingsService.Load(store);
        await File.WriteAllTextAsync(path, "broken", TestContext.Current.CancellationToken);
        await store.LoadAsync(TestContext.Current.CancellationToken);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => settings.UpdateAsync(current => current with { CloseToTray = true }));
        }

        await settings.UpdateAsync(current => current with { StartHidden = true });
        Assert.True(await store.LoadAsync(TestContext.Current.CancellationToken) is { LowImpactMode: true, CloseToTray: true });
    }

    [AvaloniaFact]
    public async Task AnAnswerWhoseSaveFindsTheFileBrokenIsKept()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        var settings = SettingsService.Load(store);
        await File.WriteAllTextAsync(path, "broken", TestContext.Current.CancellationToken);

        await settings.UpdateAsync(current => current with { Updates = current.Updates with { Mode = UpdateMode.Notify } });

        Assert.Equal(UpdateMode.Notify, settings.Current.Updates.Mode);
        Assert.Equal(UpdateMode.Notify, (await store.LoadAsync(TestContext.Current.CancellationToken)).Updates.Mode);
    }

    [Fact]
    public async Task AtStartupKeepsTheSettingsTheAppStartedWith()
    {
        var settings = new SettingsService(new InMemorySettingsStore(), new AppSettings());

        await settings.UpdateAsync(current => current with { LowImpactMode = true });

        Assert.False(settings.AtStartup.LowImpactMode);
        Assert.True(settings.Current.LowImpactMode);
    }

    [Fact]
    public async Task AnUpdateThatChangesNothingIsNotSaved()
    {
        var store = new InMemorySettingsStore();
        var settings = new SettingsService(store, new AppSettings());
        var changes = 0;
        settings.Changed += (_, _) => changes++;

        await settings.UpdateAsync(current => current with { CloseToTray = false });

        Assert.Empty(store.Saved);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task SavesRunInOrderSoTheLastChangeWins()
    {
        var store = new InMemorySettingsStore { HoldSaves = new TaskCompletionSource() };
        var settings = new SettingsService(store, new AppSettings());

        var first = settings.UpdateAsync(current => current with { CloseToTray = true });
        var second = settings.UpdateAsync(current => current with { CloseToTray = false, LowImpactMode = true });
        var third = settings.UpdateAsync(current => current with { CloseToTray = true });
        store.HoldSaves.SetResult();
        await Task.WhenAll(first, second, third);

        Assert.Equal([true, false, true], store.Saved.Select(saved => saved.CloseToTray));
        Assert.Equal(settings.Current, store.Stored);
    }

    // Such as a mute that follows from another device: a crash after both must not leave the first one alone in the file.
    [Fact]
    public async Task AChangeMadeBecauseOfAnotherIsSavedAfterIt()
    {
        var store = new InMemorySettingsStore();
        var settings = new SettingsService(store, new AppSettings());
        settings.Changed += (_, _) => settings.Save(current => current with { LowImpactMode = !current.CloseToTray });

        settings.Save(current => current with { CloseToTray = true, LowImpactMode = true });
        await settings.FlushAsync();

        Assert.False(settings.Current.LowImpactMode);
        Assert.Equal(settings.Current, store.Stored);
    }

    [Fact]
    public async Task AFailedSaveIsReportedAndTheNextChangeIsStillSaved()
    {
        var store = new InMemorySettingsStore { FailWith = new IOException("disk full") };
        var settings = new SettingsService(store, new AppSettings());

        await Assert.ThrowsAsync<IOException>(() => settings.UpdateAsync(current => current with { CloseToTray = true }));
        store.FailWith = null;
        await settings.UpdateAsync(current => current with { LowImpactMode = true });

        // The failed change is saved again with the next one.
        Assert.True(store.Stored.CloseToTray);
        Assert.True(store.Stored.LowImpactMode);
    }

    [Fact]
    public async Task FlushWaitsForPendingSavesAndDoesNotThrow()
    {
        var store = new InMemorySettingsStore { HoldSaves = new TaskCompletionSource(), FailWith = new IOException("locked") };
        var settings = new SettingsService(store, new AppSettings());
        var save = settings.UpdateAsync(current => current with { CloseToTray = true });

        var flush = settings.FlushAsync();
        Assert.False(flush.IsCompleted);
        store.HoldSaves.SetResult();

        await flush;
        Assert.True(save.IsFaulted);
    }
}
