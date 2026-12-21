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
        using var settings = new JsonSettingsStore(paths.SettingsFilePath);
        var launch = new UpdaterLaunch(paths.Layout, StartedByUpdater: false);

        using (var updater = Updater.Create(launch, new AppInfo("SoundNation", "0.0.1", sourceRevision: null), paths, settings))
        {
            Assert.False(updater.ApplyPendingUpdateAtStartup(["--minimized"], startedByUpdater: false));
            updater.Start();
            updater.StopAndApplyOnExit();
        }

        var log = File.ReadAllText(Path.Combine(program, "data", "Logs", Updater.LogFileName));
        Assert.Contains("SoundNation 0.0.1 started (Portable). This copy has no updater; no update checks.", log, StringComparison.Ordinal);
        Assert.Equal(["Logs"], Directory.EnumerateDirectories(Path.Combine(program, "data")).Select(Path.GetFileName));
        Assert.False(Directory.Exists(_directory.Combine("Roaming")));
        Assert.False(Directory.Exists(_directory.Combine("Local")));
    }
}
