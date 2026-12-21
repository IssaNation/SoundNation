using SoundNation.App.Settings;
using SoundNation.App.Updates;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class SettingsResetLogTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task EveryResetIsWrittenToTheUpdateLogWithOnlyTheFileName()
    {
        var settingsPath = _directory.Combine("settings.json");
        var logsDirectory = _directory.Combine("Logs");
        await File.WriteAllTextAsync(settingsPath, "broken at startup", _cancellationToken);
        using var store = new JsonSettingsStore(settingsPath);
        Program.LogSettingsResets(store, logsDirectory);

        // Found at startup, as Program.Main loads the settings.
        var settings = SettingsService.Load(store);
        var keptAtStartup = Path.GetFileName(store.UnreadableCopyPath);

        // Found later in the run, by a change from the Settings page.
        await File.WriteAllTextAsync(settingsPath, "broken later", _cancellationToken);
        await settings.UpdateAsync(current => current with { CloseToTray = true });
        var keptLater = Path.GetFileName(store.UnreadableCopyPath);

        var lines = await File.ReadAllLinesAsync(Path.Combine(logsDirectory, Updater.LogFileName), _cancellationToken);
        Assert.NotEqual(keptAtStartup, keptLater);
        Assert.Collection(
            lines,
            line => Assert.EndsWith($"update checks are off. The unreadable file was kept as {keptAtStartup}.", line, StringComparison.Ordinal),
            line => Assert.EndsWith($"update checks are off. The unreadable file was kept as {keptLater}.", line, StringComparison.Ordinal));
        Assert.All(lines, line => Assert.Contains(" ERROR ", line, StringComparison.Ordinal));
        Assert.All(lines, line => Assert.DoesNotContain(_directory.Path, line, StringComparison.OrdinalIgnoreCase));
    }
}
