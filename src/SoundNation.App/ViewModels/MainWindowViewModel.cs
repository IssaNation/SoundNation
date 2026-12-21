using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Settings;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;
using SoundNation.Core;

namespace SoundNation.App.ViewModels;

/// <summary>
/// The main window: which page is showing.
/// </summary>
internal sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly SettingsPageViewModel _settings;
    private readonly Dictionary<AppPage, PageViewModel> _pages;

    public MainWindowViewModel(AppInfo appInfo, IAudioDeviceCatalog deviceCatalog, SettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(appInfo);

        Title = appInfo.ProductName;
        _settings = new SettingsPageViewModel(appInfo, deviceCatalog, settings);
        _pages = new Dictionary<AppPage, PageViewModel>
        {
            [AppPage.Mixer] = new MixerPageViewModel(),
            [AppPage.Soundboard] = new SoundboardPageViewModel(),
            [AppPage.Microphone] = new MicrophonePageViewModel(),
            [AppPage.Devices] = new DevicesPageViewModel(),
            [AppPage.Settings] = _settings,
        };
        CurrentPage = _pages[AppPage.Mixer];
    }

    public string Title { get; }

    [ObservableProperty]
    public partial PageViewModel CurrentPage { get; private set; }

    public void NavigateTo(AppPage page)
    {
        var target = _pages[page];
        if (ReferenceEquals(target, CurrentPage))
        {
            return;
        }

        CurrentPage = target;
        target.OnNavigatedTo();
    }

    public void Dispose() => _settings.Dispose();
}
