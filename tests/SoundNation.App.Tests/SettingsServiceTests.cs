using SoundNation.App.Settings;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task AChangeIsSavedAndReadBackAtTheNextStart()
    {
        var path = _directory.Combine(Path.Combine("SoundNation", "settings.json"));
        using (var first = SettingsService.Load(path))
        {
            await first.UpdateAsync(settings => settings with { CloseToTray = true, LowImpactMode = true });
        }

        using var second = SettingsService.Load(path);

        Assert.True(second.AtStartup.CloseToTray);
        Assert.True(second.AtStartup.LowImpactMode);
        Assert.Equal(second.AtStartup, second.Current);
    }

    [Fact]
    public void AMissingFileGivesTheDefaults()
    {
        using var settings = SettingsService.Load(_directory.Combine("settings.json"));

        Assert.Equal(new AppSettings(), settings.Current);
        Assert.False(File.Exists(_directory.Combine("settings.json")));
    }

    [Fact]
    public async Task AtStartupKeepsTheSettingsTheAppStartedWith()
    {
        using var settings = new SettingsService(new InMemorySettingsStore(), new AppSettings());

        await settings.UpdateAsync(current => current with { LowImpactMode = true });

        Assert.False(settings.AtStartup.LowImpactMode);
        Assert.True(settings.Current.LowImpactMode);
    }

    [Fact]
    public async Task AnUpdateThatChangesNothingIsNotSaved()
    {
        var store = new InMemorySettingsStore();
        using var settings = new SettingsService(store, new AppSettings());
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
        using var settings = new SettingsService(store, new AppSettings());

        var first = settings.UpdateAsync(current => current with { CloseToTray = true });
        var second = settings.UpdateAsync(current => current with { CloseToTray = false, LowImpactMode = true });
        var third = settings.UpdateAsync(current => current with { CloseToTray = true });
        store.HoldSaves.SetResult();
        await Task.WhenAll(first, second, third);

        Assert.Equal([true, false, true], store.Saved.Select(saved => saved.CloseToTray));
        Assert.Equal(settings.Current, store.Stored);
    }

    [Fact]
    public async Task AFailedSaveIsReportedAndTheNextChangeIsStillSaved()
    {
        var store = new InMemorySettingsStore { FailWith = new IOException("disk full") };
        using var settings = new SettingsService(store, new AppSettings());

        await Assert.ThrowsAsync<IOException>(() => settings.UpdateAsync(current => current with { CloseToTray = true }));
        store.FailWith = null;
        await settings.UpdateAsync(current => current with { LowImpactMode = true });

        Assert.True(store.Stored.CloseToTray);
        Assert.True(store.Stored.LowImpactMode);
    }

    [Fact]
    public async Task FlushWaitsForPendingSavesAndDoesNotThrow()
    {
        var store = new InMemorySettingsStore { HoldSaves = new TaskCompletionSource(), FailWith = new IOException("locked") };
        using var settings = new SettingsService(store, new AppSettings());
        var save = settings.UpdateAsync(current => current with { CloseToTray = true });

        var flush = settings.FlushAsync();
        Assert.False(flush.IsCompleted);
        store.HoldSaves.SetResult();

        await flush;
        Assert.True(save.IsFaulted);
    }
}
