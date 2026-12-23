using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels;

/// <summary>
/// The main window: which page is showing, and what is around it.
/// </summary>
internal sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly Dictionary<AppPage, PageViewModel> _pages;

    public MainWindowViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Title = services.Info.ProductName;
        StatusStrip = new(services);
        _pages = new()
        {
            [AppPage.Mixer] = new MixerPageViewModel(services),
            [AppPage.Soundboard] = new SoundboardPageViewModel(services),
            [AppPage.Microphone] = new MicrophonePageViewModel(services),
            [AppPage.Devices] = new DevicesPageViewModel(services),
            [AppPage.Profiles] = new ProfilesPageViewModel(services),
            [AppPage.Hotkeys] = new HotkeysPageViewModel(services),
            [AppPage.Settings] = new SettingsPageViewModel(services),
            [AppPage.Setup] = new SetupPageViewModel(services),
        };
        services.Navigator = NavigateTo;

        // Settings that could not be opened just now may well say that the setup was done.
        var needsSetup = !services.Settings.Current.Setup.Completed && services.Settings.LoadProblem != SettingsLoadProblem.NotOpened;
        Page = needsSetup ? AppPage.Setup : WindowSettings.OpensOnMixer ? AppPage.Mixer : AppPage.Soundboard;
        CurrentPage = _pages[Page];
        CurrentPage.OnNavigatedTo();
    }

    public string Title { get; }

    /// <summary>Gets the line under the title bar.</summary>
    public StatusStripViewModel StatusStrip { get; }

    /// <summary>Gets the short messages at the bottom of the window.</summary>
    public Notices Notices => _services.Notices;

    /// <summary>Gets how the window was left.</summary>
    public WindowSettings WindowSettings => _services.Settings.Current.Window;

    /// <summary>Gets which page is showing.</summary>
    [ObservableProperty]
    public partial AppPage Page { get; private set; }

    [ObservableProperty]
    public partial PageViewModel CurrentPage { get; private set; }

    public void NavigateTo(AppPage page)
    {
        var target = _pages[page];
        if (ReferenceEquals(target, CurrentPage))
        {
            return;
        }

        // This before Page: the window then selects the page in its list, which comes here again and must find it open.
        CurrentPage.OnNavigatedFrom();
        CurrentPage = target;
        Page = page;
        target.OnNavigatedTo();
        if (page is AppPage.Mixer or AppPage.Soundboard)
        {
            _services.Settings.Save(settings => settings with { Window = settings.Window with { OpensOnMixer = page == AppPage.Mixer } });
        }
    }

    /// <summary>
    /// Told by the window how to find out whether the user writes in it.
    /// </summary>
    public void SetTyping(Func<bool> isTyping) => _services.Hotkeys.IsTyping = isTyping;

    /// <summary>
    /// Told by the window whether it can be seen, so that nothing is drawn or polled when it cannot.
    /// </summary>
    /// <param name="isVisible">Whether it is neither hidden nor minimised.</param>
    public void SetWindowVisible(bool isVisible) => _services.Poll.IsWindowVisible = isVisible;

    /// <summary>
    /// Remembers the window's size for the next start.
    /// </summary>
    /// <param name="width">The width when it is not maximised.</param>
    /// <param name="height">The height when it is not maximised.</param>
    /// <param name="isMaximized">Whether it is maximised.</param>
    public void SaveWindow(double width, double height, bool isMaximized) => _services.Settings.Save(settings => settings with
    {
        Window = settings.Window with { Width = width, Height = height, Maximized = isMaximized },
    });

    public void Dispose()
    {
        CurrentPage.OnNavigatedFrom();
        StatusStrip.Dispose();
    }
}
