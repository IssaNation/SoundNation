using Avalonia;
using Avalonia.Threading;
using SoundNation.App.Diagnostics;
using SoundNation.App.Settings;
using SoundNation.App.Shell;
using SoundNation.App.Startup;
using SoundNation.App.Updates;
using SoundNation.Core;
using SoundNation.Core.Backups;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;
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
        if (!TryBecomeFirst(instance, ActivationTimeout, SlotTimeout, () => MessageBox.Show(appInfo.ProductName, NoAnswerText(appInfo.ProductName))))
        {
            return 0;
        }

        // Disposed before the slot is free, so a copy that waits for the slot finds the settings free too.
        using var dataLock = DataLock.TryTake(paths.SettingsDirectory);
        if (dataLock is null)
        {
            MessageBox.Show(appInfo.ProductName, OtherSessionText(appInfo.ProductName));
            return 0;
        }

        // From here on this is the only copy that writes to the log.
        using var log = new AppLog(paths.LogsDirectory, TimeProvider.System);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                log.WriteCrash(exception);
            }
        };
        log.Write($"{appInfo} started: {launch.Layout}{(launch.StartedByUpdater ? ", by the installer" : "")}, Windows {Environment.OSVersion.Version}.");

        // Backups are made and restored here and nowhere else: the slot is won, and nothing has read the
        // settings or opened the library yet.
        var backupReport = new BackupStore(paths.LibraryDirectory, paths.SettingsFilePath, log: log.Write).RunAtStart(appInfo.Version);

        // The only store on the settings file, shared by the window and the updater. The settings are
        // read now because low-impact mode (software rendering) must be chosen before Avalonia starts,
        // and not before the slot is won: a copy that was still quitting may have just written them, and
        // an older state could turn on a microphone that it had muted.
        using var store = new JsonSettingsStore(paths.SettingsFilePath);
        LogSettingsResets(store, log);
        var settings = SettingsService.Load(store);

        using var updater = Updater.Create(launch, appInfo, paths, settings, store);

        // Only the first start after a restore knows what became of it, and has to tell the user. The update can wait
        // until this copy quits.
        if (backupReport.Restore is null && updater.ApplyPendingUpdateAtStartup(args, launch.StartedByUpdater))
        {
            // An update downloaded in an earlier session is installed now, before any window has
            // opened; the installer starts the new version as soon as this process has exited.
            log.Write("Stopped, to install an update.");
            return 0;
        }

        ProcessPriority.Raise();
        updater.Start();

        // Requests are accepted only after setup, once Avalonia's dispatcher exists to receive them.
        instance.ActivationRequested += (_, _) => Dispatcher.UIThread.Post(MainWindowActivator.Activate);
        var start = new App.Start(appInfo, paths, settings, log, updater.Coordinator, instance.StopListening, backupReport, restart.Request);
        var exitCode = ConfigureAvalonia(AppBuilder.Configure(() => new App(start)))
            .With(RenderingOptions.ForSettings(settings.AtStartup))
            .AfterSetup(_ => instance.ListenForActivation())
            .StartWithClassicDesktopLifetime(args);

        updater.Stop();
        if (WindowsSession.IsEnding)
        {
            // Nothing may start now. The next start does what the restart was for.
            restart.Cancel();
        }

        if (!restart.IsRequested)
        {
            // A downloaded update is installed after this process exits. Not when the program starts again right
            // away: the installer and the new process would get in each other's way.
            updater.ApplyOnExit();
        }

        log.Write($"{appInfo} stopped{(WindowsSession.IsEnding ? ", because Windows ends the session" : "")}.");
        return exitCode;
    }

    /// <summary>
    /// Makes this copy the one that runs, or shows the one that does.
    /// </summary>
    /// <param name="instance">The single-instance slot.</param>
    /// <param name="activationTimeout">How long the other copy may take to answer.</param>
    /// <param name="slotTimeout">How long to wait for a copy that is quitting.</param>
    /// <param name="tell">Tells the user that the other copy neither answers nor quits.</param>
    /// <returns>Whether this copy goes on. If not, it must exit.</returns>
    internal static bool TryBecomeFirst(SingleInstance instance, TimeSpan activationTimeout, TimeSpan slotTimeout, Action tell)
    {
        if (instance.IsFirstInstance)
        {
            return true;
        }

        // A copy is already running: bring its window forward instead of opening a second one.
        if (instance.TryActivateFirstInstance(activationTimeout))
        {
            return false;
        }

        // It did not answer. If it is exiting, the slot is free soon and this copy starts in its place. If it
        // goes on holding the slot, for example because it runs as administrator and this copy cannot reach it,
        // the user has to hear why nothing opens.
        if (instance.TryClaimSlot(slotTimeout))
        {
            return true;
        }

        tell();
        return false;
    }

    // Each time the settings file cannot be read, at this start or later in the run, it is kept aside and the
    // settings are reset. Connected before the first load, so a reset found at startup is logged too.
    internal static void LogSettingsResets(JsonSettingsStore store, AppLog log) =>
        store.SettingsReset += (_, _) => log.Write("The settings file could not be read. It was kept, and the settings were reset.");

    private static string NoAnswerText(string productName) =>
        $"{productName} is already running, but it does not answer. It may be running as administrator.\n\n"
        + "Look for its icon in the notification area, next to the clock. If you cannot find it, end it in Task Manager and start it again.";

    private static string OtherSessionText(string productName) =>
        $"{productName} is already running where you are signed in to this PC a second time, for example through a remote desktop.\n\n"
        + "Quit it there first.";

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
