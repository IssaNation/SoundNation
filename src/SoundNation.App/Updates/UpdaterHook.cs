using SoundNation.Core.Paths;
using Velopack;

namespace SoundNation.App.Updates;

/// <summary>
/// Hands control to the installer framework (Velopack) at the very start of <c>Main</c>. When Windows
/// starts the program as an install, update or uninstall hook, Velopack does its work and exits the
/// process inside <see cref="Run"/>, before any window, single-instance check or settings load.
/// </summary>
internal static class UpdaterHook
{
    /// <summary>
    /// Runs Velopack's startup code, unless this copy has no updater.
    /// </summary>
    /// <param name="args">The program's command-line arguments.</param>
    /// <returns>What this start is.</returns>
    public static UpdaterLaunch Run(string[] args)
    {
        var layout = AppPaths.DetectLayout(AppContext.BaseDirectory, File.Exists);
        var launch = new UpdaterLaunch(layout, StartedByUpdater: false);
        if (!launch.CanUpdate)
        {
            // Without Update.exe nothing can send a hook, and Velopack would only create its log
            // folder in %LOCALAPPDATA%. The no-update portable zip must not write outside its folder.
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
            .OnRestarted(_ => startedByUpdater = true)
            .Run();

        return launch with { StartedByUpdater = startedByUpdater };
    }
}
