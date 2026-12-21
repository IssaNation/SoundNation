using Avalonia;
using Avalonia.Threading;
using SoundNation.Platform.Windows;

namespace SoundNation.App;

internal static class Program
{
    private const string ApplicationId = "SoundNation";
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);

    [STAThread]
    public static int Main(string[] args)
    {
        // ===================================================================================
        // UPDATER HOOK: keep this the first statement in Main.
        // Velopack's VelopackApp.Build().Run() goes here (milestone 0, check 4). When Windows
        // starts the app as an install, update or uninstall hook, Velopack does its work and
        // exits the process here, before any window, single-instance check or settings load.
        // Nothing else may be moved above this point.
        // ===================================================================================

        using var instance = new SingleInstance(ApplicationId);
        if (!instance.IsFirstInstance)
        {
            // A copy is already running: bring its window forward instead of opening a second one.
            _ = instance.TryActivateFirstInstance(ActivationTimeout);
            return 0;
        }

        // Requests are accepted only after setup, once Avalonia's dispatcher exists to receive them.
        instance.ActivationRequested += (_, _) => Dispatcher.UIThread.Post(MainWindowActivator.Activate);
        return BuildAvaloniaApp()
            .AfterSetup(_ => instance.ListenForActivation())
            .StartWithClassicDesktopLifetime(args);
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
