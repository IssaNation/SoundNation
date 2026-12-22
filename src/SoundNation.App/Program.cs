using Avalonia;
using Avalonia.Threading;
using SoundNation.App.Settings;
using SoundNation.App.Shell;
using SoundNation.App.Startup;
using SoundNation.App.Updates;
using SoundNation.Core;
using SoundNation.Core.Backups;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;
using SoundNation.Platform.Windows;

namespace SoundNation.App;

internal static class Program
{
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);

    // A copy that is quitting holds the slot for at most this long, and a moment to end the process.
    private static readonly TimeSpan SlotTimeout = App.QuitTimeout + Updater.StopTimeout + TimeSpan.FromSeconds(1);

    [STAThread]
    public static int Main(string[] args)
    {
        // ===================================================================================
        // UPDATER HOOK: keep this the first statement in Main.
        // When Windows starts the app as an install, update or uninstall hook, Velopack does its
        // work and exits the process here, before any window, single-instance check or settings
        // load. Nothing else may be moved above this point.
        // ===================================================================================
        var launch = UpdaterHook.Run(args);

        // The product name names the data folders and the single-instance slot, so a test build packed
        // under another name (build\pack.ps1 -PackageId) never touches the real ones.
        var appInfo = AppInfo.FromAssembly(typeof(Program).Assembly);
        var paths = AppPaths.ForCurrentProcess(appInfo.ProductName);

        // Disposed last, after the slot is free and the settings file is closed.
        using var restart = new RestartRequest(args);
        using var instance = new SingleInstance(appInfo.ProductName);
        if (!instance.IsFirstInstance)
        {
            // A copy is already running: bring its window forward instead of opening a second one.
            if (instance.TryActivateFirstInstance(ActivationTimeout))
            {
                return 0;
            }

            // It did not answer. If it is exiting, the slot is free soon and this copy starts in its
            // place. If it goes on holding the slot (for example it runs as administrator, so this copy
            // cannot reach it), this copy exits.
            if (!instance.TryClaimSlot(SlotTimeout))
            {
                return 0;
            }
        }

        // Backups are made and restored here and nowhere else: the slot is won, and nothing has read the
        // settings or opened the library yet.
        var backupReport = MakeOrRestoreBackup(appInfo, paths);

        // The only store on the settings file, shared by the window and the updater. The settings are
        // read now because low-impact mode (software rendering) must be chosen before Avalonia starts,
        // and not before the slot is won: a copy that was still quitting may have just written them, and
        // an older state could turn on a microphone that it had muted.
        using var store = new JsonSettingsStore(paths.SettingsFilePath);
        LogSettingsResets(store, paths.LogsDirectory);
        var settings = SettingsService.Load(store);

        using var updater = Updater.Create(launch, appInfo, paths, store);
        if (updater.ApplyPendingUpdateAtStartup(args, launch.StartedByUpdater))
        {
            // An update downloaded in an earlier session is installed now, before any window has
            // opened; the installer starts the new version as soon as this process has exited.
            return 0;
        }

        ProcessPriority.Raise();
        updater.Start();

        // Requests are accepted only after setup, once Avalonia's dispatcher exists to receive them.
        instance.ActivationRequested += (_, _) => Dispatcher.UIThread.Post(MainWindowActivator.Activate);
        var start = new App.Start(appInfo, paths, settings, instance.StopListening, backupReport, restart.Request);
        var exitCode = ConfigureAvalonia(AppBuilder.Configure(() => new App(start)))
            .With(RenderingOptions.ForSettings(settings.AtStartup))
            .AfterSetup(_ => instance.ListenForActivation())
            .StartWithClassicDesktopLifetime(args);

        // A downloaded update is installed after this process exits. If the program starts again right away,
        // the new process does it, after it has restored what the restart was for.
        if (!restart.IsRequested)
        {
            updater.StopAndApplyOnExit();
        }

        return exitCode;
    }

    private static BackupStartReport MakeOrRestoreBackup(AppInfo appInfo, AppPaths paths)
    {
        var log = new FileUpdateLog(Path.Combine(paths.LogsDirectory, App.LogFileName), TimeProvider.System);
        return new BackupStore(paths.LibraryDirectory, paths.SettingsFilePath, log: message => log.Info(message)).RunAtStart(appInfo.Version);
    }

    // Each time the settings file cannot be read, at this start or later in the run (the updater and
    // the Settings page read it again), it is kept aside and the settings are reset, with update
    // checks off. The updater's log says why the checks are off; only the file name is written, not
    // the user's path. Connected before the first load, so a reset found at startup is logged too.
    internal static void LogSettingsResets(JsonSettingsStore store, string logsDirectory)
    {
        var log = new FileUpdateLog(Path.Combine(logsDirectory, Updater.LogFileName), TimeProvider.System);
        store.SettingsReset += (_, keptAs) => log.Failure(
            $"The settings file could not be read, so the settings were reset and update checks are off. The unreadable file was kept as {Path.GetFileName(keptAs)}.");
    }

    // Used by the IDE previewer, which runs without the settings file.
    public static AppBuilder BuildAvaloniaApp() => ConfigureAvalonia(AppBuilder.Configure<App>());

    // SoundNation is Windows-only, so the Windows backend is named directly instead of detecting the platform.
    private static AppBuilder ConfigureAvalonia(AppBuilder builder) =>
        builder
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            .LogToTrace();
}
