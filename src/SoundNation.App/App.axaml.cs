using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using SoundNation.App.Settings;
using SoundNation.App.Shell;
using SoundNation.App.Startup;
using SoundNation.App.ViewModels;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core;

namespace SoundNation.App;

internal sealed partial class App : Application
{
    private static readonly Uri IconUri = new("avares://SoundNation/Assets/SoundNation.ico");
    private static readonly TimeSpan SaveOnExitTimeout = TimeSpan.FromSeconds(2);

    private readonly SettingsService? _startupSettings;

    /// <summary>
    /// Used by the IDE previewer and the headless UI tests, which do not start the desktop app.
    /// </summary>
    public App()
    {
    }

    /// <summary>
    /// Used by Program: the settings were read before Avalonia started, to choose the rendering mode.
    /// Program owns them and their store, which the updater still uses after the window has closed.
    /// </summary>
    public App(SettingsService settings) => _startupSettings = settings;

    /// <summary>
    /// Gets the main window's host once the desktop app is running.
    /// </summary>
    internal MainWindowHost? WindowHost { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // The composition root: the only place that chooses concrete implementations.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = _startupSettings
                ?? throw new InvalidOperationException("The desktop app is started by Program, which passes in the settings.");
            var arguments = StartupArguments.Parse(desktop.Args ?? []);
            var catalog = new AudioDeviceCatalog();
            var appInfo = AppInfo.FromAssembly(typeof(App).Assembly);
            var viewModel = new MainWindowViewModel(appInfo, catalog, settings);
            var icon = new WindowIcon(AssetLoader.Open(IconUri));

            // The app quits through the window host (the window really closed, or Quit in the tray
            // menu), never because "the last window" closed: the tray menu is a window too, and with
            // --minimized there is no window at all until it is opened.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var host = new MainWindowHost(CreateWindow, () => settings.Current.CloseToTray, () => desktop.Shutdown());
            WindowHost = host;
            TrayIcon.SetIcons(this, [AppTrayIcon.Create(appInfo.ProductName, icon, host)]);

            if (!arguments.StartMinimized)
            {
                // The lifetime shows MainWindow once the app has started.
                host.GetOrCreateWindow();
            }

            DesktopShutdown.Attach(desktop, host, () =>
            {
                viewModel.Dispose();
                catalog.Dispose();
                // A setting changed just before quitting must still reach the disk.
                settings.FlushAsync().Wait(SaveOnExitTimeout);
            });

            MainWindow CreateWindow()
            {
                var window = new MainWindow { DataContext = viewModel, Icon = icon };
                if (arguments.Theme is { } theme)
                {
                    window.RequestedThemeVariant = theme;
                }

                desktop.MainWindow = window;
                return window;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
