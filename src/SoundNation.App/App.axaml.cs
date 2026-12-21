using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SoundNation.App.ViewModels;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core;

namespace SoundNation.App;

internal sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // The composition root: the only place that chooses concrete implementations.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var catalog = new AudioDeviceCatalog();
            var appInfo = AppInfo.FromAssembly(typeof(App).Assembly);
            var viewModel = new MainWindowViewModel(appInfo, catalog);

            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) =>
            {
                viewModel.Dispose();
                catalog.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
