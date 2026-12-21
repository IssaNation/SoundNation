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
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            .LogToTrace();
}
