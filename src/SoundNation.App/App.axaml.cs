using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SoundNation.App.Settings;
using SoundNation.App.ViewModels;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core;

namespace SoundNation.App;

internal sealed partial class App : Application
{
    private static readonly TimeSpan SaveOnExitTimeout = TimeSpan.FromSeconds(2);

    private readonly SettingsService? _startupSettings;

    /// <summary>
    /// Used by the IDE previewer and the headless UI tests.
    /// </summary>
    public App()
    {
    }

    /// <summary>
    /// Used by Program: the settings were read before Avalonia started, to choose the rendering mode.
    /// </summary>
    public App(SettingsService settings) => _startupSettings = settings;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // The composition root: the only place that chooses concrete implementations.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = _startupSettings ?? SettingsService.Load(SettingsService.DefaultFilePath);
            var catalog = new AudioDeviceCatalog();
            var appInfo = AppInfo.FromAssembly(typeof(App).Assembly);
            var viewModel = new MainWindowViewModel(appInfo, catalog, settings);

            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) =>
            {
                viewModel.Dispose();
                catalog.Dispose();
                // A setting changed just before quitting must still reach the disk.
                settings.FlushAsync().Wait(SaveOnExitTimeout);
                settings.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
