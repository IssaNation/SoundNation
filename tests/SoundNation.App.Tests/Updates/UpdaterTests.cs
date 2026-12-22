using SoundNation.App.Settings;
using SoundNation.App.Updates;
using SoundNation.Core;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests.Updates;

public sealed class UpdaterTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void TheTestHostIsNotAnInstallSoVelopackIsNotStarted()
    {
        var launch = UpdaterHook.Run([]);

        Assert.Equal(AppLayout.Unpackaged, launch.Layout);
        Assert.False(launch.CanUpdate);
        Assert.False(launch.StartedByUpdater);
    }

    [Theory]
    [InlineData(AppLayout.Installed, true)]
    [InlineData(AppLayout.Portable, false)]
    [InlineData(AppLayout.Unpackaged, false)]
    public void OnlyAnInstalledCopyCanUpdate(AppLayout layout, bool canUpdate)
    {
        Assert.Equal(canUpdate, new UpdaterLaunch(layout, StartedByUpdater: false).CanUpdate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APortableCopyWithoutAnUpdaterOnlyLogsThatItHasNone(bool otherUpdateExeOneFolderUp)
    {
        // The portable zip: a 'portable' marker beside the program, no Velopack manifest. It may be
        // unpacked in a folder that holds some other program's Update.exe.
        var program = Directory.CreateDirectory(_directory.Combine("SoundNation")).FullName;
        File.WriteAllText(Path.Combine(program, AppPaths.PortableMarkerFileName), string.Empty);
        if (otherUpdateExeOneFolderUp)
        {
            File.WriteAllText(_directory.Combine(AppPaths.UpdaterFileName), "another program's updater");
        }

        var paths = new AppPaths(program, _directory.Combine("Roaming"), _directory.Combine("Local"), "SoundNation", File.Exists);
        using var store = new JsonSettingsStore(paths.SettingsFilePath);
        var launch = new UpdaterLaunch(paths.Layout, StartedByUpdater: false);

        using (var updater = Updater.Create(launch, new AppInfo("SoundNation", "0.0.1", sourceRevision: null), paths, SettingsService.Load(store), store))
        {
            Assert.Null(updater.Coordinator);
            Assert.False(updater.ApplyPendingUpdateAtStartup(["--minimized"], startedByUpdater: false));
            updater.Start();
            updater.Stop();
            updater.ApplyOnExit();
        }

        var log = File.ReadAllText(Path.Combine(program, "data", "Logs", Updater.LogFileName));
        Assert.Contains("SoundNation 0.0.1 started (Portable). This copy has no updater; no update checks.", log, StringComparison.Ordinal);
        Assert.Equal(["Logs"], Directory.EnumerateDirectories(Path.Combine(program, "data")).Select(Path.GetFileName));
        Assert.False(Directory.Exists(_directory.Combine("Roaming")));
        Assert.False(Directory.Exists(_directory.Combine("Local")));
    }

    [Fact]
    public void AnInstalledTestBuildWithoutATestFeedMakesNoUpdateChecks()
    {
        var paths = new AppPaths(_directory.Combine("current"), _directory.Combine("Roaming"), _directory.Combine("Local"), "SoundNation.UpdateTest", _ => false);
        using var store = new JsonSettingsStore(paths.SettingsFilePath);
        var launch = new UpdaterLaunch(AppLayout.Installed, StartedByUpdater: false);

        using (var updater = Updater.Create(launch, new AppInfo("SoundNation.UpdateTest", "0.0.1", sourceRevision: null), paths, SettingsService.Load(store), store, readVariable: _ => null))
        {
            Assert.False(updater.ApplyPendingUpdateAtStartup([], startedByUpdater: false));
            updater.Start();
            updater.Stop();
            updater.ApplyOnExit();
        }

        var log = File.ReadAllText(Path.Combine(paths.LogsDirectory, Updater.LogFileName));
        Assert.Contains(
            "SoundNation.UpdateTest 0.0.1 started (Installed). A test build checks only a test feed, and SOUNDNATION_UPDATE_FEED is not set; no update checks.",
            log,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AnInstalledSoundNationTakesUpdatesFromGitHubWithoutReadingTheTestFeedVariable()
    {
        var paths = new AppPaths(_directory.Combine("current"), _directory.Combine("Roaming"), _directory.Combine("Local"), "SoundNation", _ => false);
        using var store = new JsonSettingsStore(paths.SettingsFilePath);
        var launch = new UpdaterLaunch(AppLayout.Installed, StartedByUpdater: false);

        // Only created, never started: nothing here may reach the network or an installer.
        Updater.Create(launch, new AppInfo("SoundNation", "0.2.0", sourceRevision: null), paths, SettingsService.Load(store), store, readVariable: name => throw new InvalidOperationException($"{name} was read.")).Dispose();

        var log = File.ReadAllText(Path.Combine(paths.LogsDirectory, Updater.LogFileName));
        Assert.Contains("SoundNation 0.2.0 started (Installed). Updates from https://github.com/IssaNation/SoundNation.", log, StringComparison.Ordinal);
    }
}
