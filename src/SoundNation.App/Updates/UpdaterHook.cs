using System.Security;
using SoundNation.App.Startup;
using SoundNation.Audio.Sessions;
using SoundNation.Core;
using SoundNation.Core.Paths;
using SoundNation.Platform.Windows.Startup;
using Velopack;

namespace SoundNation.App.Updates;

/// <summary>
/// Hands control to the installer framework (Velopack) at the very start of <c>Main</c>. When Windows
/// starts the program as an install, update or uninstall hook, Velopack does its work and exits the
/// process inside <see cref="Run"/>, before any window, single-instance check or settings load. Of our own there is
/// only to give the other apps their volume and device back and to take back "Start with Windows" when this copy is uninstalled.
/// </summary>
internal static class UpdaterHook
{
    // Velopack does not wait for a hook for ever, and neither does the user.
    private static readonly TimeSpan MixerTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Runs Velopack's startup code, unless this copy has no updater or this process only decodes files.
    /// </summary>
    /// <param name="args">The program's command-line arguments.</param>
    /// <returns>What this start is.</returns>
    public static UpdaterLaunch Run(string[] args)
    {
        var layout = AppPaths.DetectLayout(AppContext.BaseDirectory, File.Exists);
        var launch = new UpdaterLaunch(layout, StartedByUpdater: false);
        if (!launch.CanUpdate || DecodeWorkerMode.IsIt(args))
        {
            // Without Update.exe nothing can send a hook, and Velopack would only create its log
            // folder in %LOCALAPPDATA%. The portable zip must not write outside its folder.
            // The process that decodes files is started by the app alone, so it gets no hook either. It has
            // no rights to what Velopack looks at, and would end with an error in there.
            return launch;
        }

        // Auto-apply is off. Velopack's default installs a downloaded update right here by exiting and
        // restarting the program, before the single-instance check, and its installer stops every
        // running copy first: starting a second copy would close the one the user is using.
        // SoundNation installs updates itself instead, on quit or at the next start, and never
        // restarts a running copy (see UpdateCoordinator).
        var startedByUpdater = false;
        VelopackApp.Build()
            .SetArgs(args)
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ =>
            {
                RestoreOtherApps();
                StopStartingWithWindows(layout);
            })
            .OnRestarted(_ => startedByUpdater = true)
            .Run();

        return launch with { StartedByUpdater = startedByUpdater };
    }

    // The app itself was stopped by the installer, which gave it no time to do this.
    private static void RestoreOtherApps()
    {
        try
        {
            var paths = AppPaths.ForCurrentProcess(AppInfo.FromAssembly(typeof(UpdaterHook).Assembly).ProductName);
            var accepts = WindowsSessions.CreateFilter(Environment.GetEnvironmentVariable(WindowsSessions.OnlyVariable), Environment.ProcessPath);
            _ = MixerRecovery.Run(paths.MixerJournalPath, paths.MixerDevicesPath, accepts, MixerTimeout, _ => { });
        }
        catch (Exception)
        {
            // Whatever it is, it must not keep the app from being uninstalled.
        }
    }

    private static void StopStartingWithWindows(AppLayout layout)
    {
        try
        {
            var info = AppInfo.FromAssembly(typeof(UpdaterHook).Assembly);
            WindowsStartup.Create(info, layout, AppContext.BaseDirectory, new StartupRegistry()).RemoveOwn();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Windows ignores an entry whose program is gone. That must not keep the app from being uninstalled.
        }
    }
}
