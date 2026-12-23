using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using FluentAvalonia.Styling;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.App.Shell;
using SoundNation.App.Startup;
using SoundNation.App.Themes;
using SoundNation.App.ViewModels;
using SoundNation.App.Views;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Audio.Outputs;
using SoundNation.Audio.Sessions;
using SoundNation.Core;
using SoundNation.Core.Backups;
using SoundNation.Core.Paths;
using SoundNation.Core.Updates;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;
using SoundNation.Platform.Windows.Input;
using SoundNation.Platform.Windows.Startup;

namespace SoundNation.App;

internal sealed partial class App : Application
{
    /// <summary>
    /// How long quitting may take in all. A second copy of the app waits longer than this for its turn.
    /// </summary>
    internal static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(5);

    private static readonly Uri IconUri = new("avares://SoundNation/Assets/SoundNation.ico");

    private readonly Start? _start;

    /// <summary>
    /// Used by the IDE previewer and the headless UI tests, which do not start the desktop app.
    /// </summary>
    public App()
    {
    }

    /// <summary>
    /// Used by Program, which reads the settings before Avalonia starts, to choose the rendering mode.
    /// </summary>
    /// <param name="start">What Program has made.</param>
    public App(Start start) => _start = start;

    /// <summary>
    /// Gets the main window's host once the desktop app is running.
    /// </summary>
    internal MainWindowHost? WindowHost { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        new FluentColors().ApplyTo(Styles.OfType<FluentAvaloniaTheme>().Single());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // The composition root: the only place that chooses concrete implementations.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var start = _start
                ?? throw new InvalidOperationException("The desktop app is started by Program, which passes in the settings.");
            var settings = start.Settings;
            var arguments = StartupArguments.Parse(desktop.Args ?? []);
            var catalog = new AudioDeviceCatalog();
            var programs = new ProgramWatcher();

            // The app quits through the window host (the window really closed, or Quit in the tray
            // menu), never because "the last window" closed: the tray menu is a window too, and with
            // --minimized there is no window at all until it is opened.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MainWindowViewModel? viewModel = null;
            var icon = new WindowIcon(AssetLoader.Open(IconUri));
            var host = new MainWindowHost(CreateWindow, () => settings.Current.CloseToTray, () => desktop.Shutdown());
            var decoders = MediaDecoders.InWorkers(Environment.ProcessPath!, start.Log.Write);
            var services = new AppServices(
                start.Info, start.Paths, settings, new AudioEngine(), catalog, new WindowDialogs(() => host.Window), new GlobalHotkeys(), decoders, programs, start.Log)
            {
                Updates = start.Updates,
                StartWithWindows = WindowsStartup.Create(start.Info, start.Paths.Layout, AppContext.BaseDirectory, new StartupRegistry()),
                IsElevated = ForegroundProcess.IsCurrentProcessElevated,
                BackupReport = start.BackupReport,
                FindPrograms = programs.FindWithWindow,
                WindowsOutput = new WindowsOutput(Environment.GetEnvironmentVariable(WindowsSessions.OnlyVariable), start.Log.Write),
                Restarter = () =>
                {
                    start.RequestRestart();
                    host.Quit();
                },
            };
            services.Mixer = new MixerControl(
                settings,
                services.Audio,
                programs,
                start.Paths,
                sink => new WindowsSessions(sink, catalog, WindowsSessions.CreateFilter(Environment.GetEnvironmentVariable(WindowsSessions.OnlyVariable), Environment.ProcessPath), start.Log.Write),
                start.Log.Write);
            services.VoiceChanging = new VoiceChangerControl(
                services.Engine,
                settings,
                services.Audio,
                new(start.Paths.VoicesDirectory, start.Log.Write),
                new EngineCage(start.Info.ProductName, AppContext.BaseDirectory),
                start.Log.Write);
            var fetcher = new FileFetcher(FileFetcher.CreateClient());
            services.EngineFetching = new EngineFetching(
                settings,
                services.Audio,
                services.VoiceChanging,
                start.Paths.VoiceEngineDirectory,
                EngineList.Current,
                fetcher,
                (engine, cancellation) => EngineCompiler.CompileAsync(engine, start.Log.Write, cancellation),
                NvidiaCards.Check,
                start.Log.Write);
            services.VoiceFetching = new(VoiceCatalog.Current, fetcher, start.Paths.VoiceDownloadsDirectory, services.VoiceChanging, start.Log.Write);
            viewModel = new MainWindowViewModel(services);

            // First of all: a page that is left gives back the devices it was trying out, and the saved
            // microphone must not open for that moment. Nor does a profile go on or off any more.
            host.Quitting += (_, _) =>
            {
                services.Profiles.Dispose();
                services.Audio.Dispose();
            };
            WindowHost = host;
            _ = new Indicator(services);
            TrayIcon.SetIcons(this, [AppTrayIcon.Create(start.Info.ProductName, icon, host, services)]);

            // Also without a window: sounds and the microphone work from the notification area.
            services.Start();
            if (!arguments.StartMinimized)
            {
                // The lifetime shows MainWindow once the app has started.
                host.GetOrCreateWindow();
            }

            DesktopShutdown.Attach(desktop, host, () =>
            {
                viewModel.Dispose();

                // A copy started from now on must not be told that it was let in.
                services.Quit(QuitTimeout, ("activation", start.StopActivation), ("the device list", catalog.Dispose));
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

    /// <summary>
    /// What <c>Program</c> hands to the app. Program owns what is still used after the window has closed: the
    /// settings' store, the updater and the log.
    /// </summary>
    /// <param name="Info">The name and version of the app.</param>
    /// <param name="Paths">The data folders.</param>
    /// <param name="Settings">The settings, read after this copy won the single-instance slot.</param>
    /// <param name="Log">The log of the app.</param>
    /// <param name="Updates">What looks for updates, or <see langword="null"/> in a copy that does not update itself.</param>
    /// <param name="StopActivation">Stops letting other copies show this one's window. Called on any thread.</param>
    /// <param name="BackupReport">What became of a backup that was to be restored.</param>
    /// <param name="RequestRestart">Makes Program start the app again after it has quit.</param>
    internal sealed record Start(
        AppInfo Info,
        IAppPaths Paths,
        SettingsService Settings,
        AppLog Log,
        UpdateCoordinator? Updates,
        Action StopActivation,
        BackupStartReport BackupReport,
        Action RequestRestart);
}
