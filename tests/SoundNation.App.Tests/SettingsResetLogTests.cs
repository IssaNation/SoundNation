using SoundNation.App.Diagnostics;
using SoundNation.App.Settings;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class SettingsResetLogTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task EveryResetIsWrittenToTheLogWithoutAPath()
    {
        var settingsPath = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(settingsPath, "broken at startup", _cancellationToken);
        using var store = new JsonSettingsStore(settingsPath);
        using var log = new AppLog(_directory.Combine("Logs"), TimeProvider.System);
        Program.LogSettingsResets(store, log);

        // Found at startup, as Program.Main loads the settings.
        var settings = SettingsService.Load(store);
        Assert.Single(log.ReadLastLines(10));

        // Found later in the run, by a change from the Settings page.
        await File.WriteAllTextAsync(settingsPath, "broken later", _cancellationToken);
        await settings.UpdateAsync(current => current with { CloseToTray = true });

        var lines = log.ReadLastLines(10);
        Assert.Equal(2, lines.Count);
        Assert.All(lines, line => Assert.EndsWith("Z The settings file could not be read. It was kept, and the settings were reset.", line, StringComparison.Ordinal));
    }
}
