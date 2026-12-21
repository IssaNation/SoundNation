using Avalonia;
using Avalonia.Threading;
using SoundNation.App.Updates;
using SoundNation.Core;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;
using SoundNation.Platform.Windows;

namespace SoundNation.App;

internal static class Program
{
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);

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

        using var instance = new SingleInstance(appInfo.ProductName);
        if (!instance.IsFirstInstance)
        {
            // A copy is already running: bring its window forward instead of opening a second one.
            _ = instance.TryActivateFirstInstance(ActivationTimeout);
            return 0;
        }

        using var settings = new JsonSettingsStore(paths.SettingsFilePath);
        using var updater = Updater.Create(launch, appInfo, paths, settings);
        if (updater.ApplyPendingUpdateAtStartup(args, launch.StartedByUpdater))
        {
            // An update downloaded in an earlier session is installed now, before any window has
            // opened; the installer starts the new version as soon as this process has exited.
            return 0;
        }

        updater.Start();

        // Requests are accepted only after setup, once Avalonia's dispatcher exists to receive them.
        instance.ActivationRequested += (_, _) => Dispatcher.UIThread.Post(MainWindowActivator.Activate);
        var exitCode = BuildAvaloniaApp()
            .AfterSetup(_ => instance.ListenForActivation())
            .StartWithClassicDesktopLifetime(args);

        // The window has closed: a downloaded update is installed after this process exits.
        updater.StopAndApplyOnExit();
        return exitCode;
    }

    // Also used by the IDE previewer. SoundNation is Windows-only, so the Windows backend is named
    // directly instead of detecting the platform.
    public static AppBuilder BuildAvaloniaApp()
    {
        // WINDOW SHELL: the settings are read here, before Avalonia starts, because low-impact mode
        // (software rendering) can only be chosen now. The App takes them over for the rest of the run.
        // Names are qualified so that this change stays inside this method.
        var settings = Settings.SettingsService.Load(Settings.SettingsService.DefaultFilePath);
        return AppBuilder.Configure(() => new App(settings))
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            .With(Startup.RenderingOptions.ForSettings(settings.AtStartup))
            .LogToTrace();
    }
}
