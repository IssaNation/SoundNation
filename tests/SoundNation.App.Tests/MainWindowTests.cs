using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;

namespace SoundNation.App.Tests;

public sealed class MainWindowTests
{
    private static readonly string[] ExpectedNavigation = ["Mixer", "Soundboard", "Microphone", "Devices", "Profiles", "Hotkeys", "Settings"];

    public static TheoryData<string, Type, Type> Pages => new()
    {
        { "Mixer", typeof(MixerPageViewModel), typeof(MixerPage) },
        { "Soundboard", typeof(SoundboardPageViewModel), typeof(SoundboardPage) },
        { "Microphone", typeof(MicrophonePageViewModel), typeof(MicrophonePage) },
        { "Devices", typeof(DevicesPageViewModel), typeof(DevicesPage) },
        { "Profiles", typeof(ProfilesPageViewModel), typeof(ProfilesPage) },
        { "Hotkeys", typeof(HotkeysPageViewModel), typeof(HotkeysPage) },
        { "Settings", typeof(SettingsPageViewModel), typeof(SettingsPage) },
    };

    [AvaloniaFact]
    public void TheWindowHasTheNavigationItemsInOrder()
    {
        var (window, _) = ShowWindow();

        var labels = NavigationItems(window).Select(item => item.Content as string);

        Assert.Equal(ExpectedNavigation, labels);
        window.Close();
    }

    [AvaloniaFact]
    public void TheNavigationItemsAreOnScreen()
    {
        var (window, _) = ShowWindow();

        var visibleLabels = window.GetVisualDescendants()
            .OfType<FANavigationViewItem>()
            .Where(item => item.IsEffectivelyVisible)
            .Select(item => item.Content as string)
            .ToList();

        Assert.All(ExpectedNavigation, label => Assert.Contains(label, visibleLabels));
        window.Close();
    }

    [AvaloniaFact]
    public void TheSoundboardShowsAtStart()
    {
        var (window, viewModel) = ShowWindow();

        Assert.IsType<SoundboardPageViewModel>(viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants().OfType<SoundboardPage>());
        Assert.Equal("Soundboard", SelectedItem(window));
        window.Close();
    }

    // Regression: SelectionItem.Select from a screen reader or other UI Automation client did not
    // change the page, because the stock item's automation peer looks for a ListBox-like parent.
    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public void UIAutomationSelectSwitchesToThePage(string name, Type viewModelType, Type viewType)
    {
        var (window, viewModel) = ShowWindow();
        // Start somewhere else, so selecting the Soundboard is a change too.
        SelectThroughAutomation(window, name == "Devices" ? "Settings" : "Devices");

        var item = SelectThroughAutomation(window, name);

        Assert.IsType(viewModelType, viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants(), visual => visual.GetType() == viewType);
        Assert.True(Peer(item).GetProvider<ISelectionItemProvider>()!.IsSelected);
        window.Close();
    }

    [AvaloniaFact]
    public void EveryNavigationItemAndPageHasAnAutomationName()
    {
        var (window, viewModel) = ShowWindow();

        foreach (var item in NavigationItems(window))
        {
            var label = (string)item.Content!;
            var peer = Peer(item);
            Assert.Equal(label, peer.GetName());
            Assert.Equal(AutomationControlType.ListItem, peer.GetAutomationControlType());
            Assert.False(string.IsNullOrEmpty(peer.GetAutomationId()));

            SelectThroughAutomation(window, label);
            var page = Assert.Single(window.GetVisualDescendants().OfType<UserControl>(), control => control.DataContext == viewModel.CurrentPage);
            Assert.Equal(label, AutomationProperties.GetName(page));
            Assert.Equal(AutomationLandmarkType.Main, AutomationProperties.GetLandmarkType(page));
        }

        window.Close();
    }

    [AvaloniaFact]
    public void EveryVisibleFocusableControlHasAnAutomationName()
    {
        var (window, _) = ShowWindow();

        foreach (var label in ExpectedNavigation)
        {
            SelectThroughAutomation(window, label);

            var unnamed = window.GetVisualDescendants()
                .OfType<Control>()
                .Where(control => control.Focusable && control.IsEffectivelyVisible)
                .Where(control => string.IsNullOrWhiteSpace(Peer(control).GetName()))
                .Select(control => $"{label} page: {control.GetType().Name} {control.Name}");
            Assert.Empty(unnamed);
        }

        window.Close();
    }

    [AvaloniaFact]
    public void TabReachesTheNavigationAndArrowsWithEnterSwitchPages()
    {
        var (window, viewModel) = ShowWindow();

        // The first Tab stop is the page that shows.
        Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Equal("Soundboard", Focused(window)?.Content);

        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal("Microphone", Focused(window)?.Content);
        Assert.IsType<SoundboardPageViewModel>(viewModel.CurrentPage);

        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.IsType<MicrophonePageViewModel>(viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants().OfType<MicrophonePage>());

        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Press(window, Key.Space, PhysicalKey.Space);
        Assert.IsType<DevicesPageViewModel>(viewModel.CurrentPage);
        window.Close();
    }

    [AvaloniaFact]
    public void TabMovesFromThePagesToTheSettingsItemAndEnterOpensIt()
    {
        // As in WinUI's navigation view, the menu items and the footer items are one tab stop each;
        // the arrow keys move within them.
        var (window, viewModel) = ShowWindow();
        Press(window, Key.Tab, PhysicalKey.Tab);

        Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Equal("Settings", Focused(window)?.Content);

        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.IsType<SettingsPageViewModel>(viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants().OfType<SettingsPage>());
        window.Close();
    }

    [AvaloniaFact]
    public void TheNavigationFollowsAPageThatWasOpenedElsewhere()
    {
        var (window, viewModel) = ShowWindow();

        // The setup is not in the navigation, so nothing is selected there.
        viewModel.NavigateTo(AppPage.Setup);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(SelectedItem(window));
        Assert.Single(window.GetVisualDescendants().OfType<SetupPage>());

        viewModel.NavigateTo(AppPage.Devices);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Devices", SelectedItem(window));
        window.Close();
    }

    [AvaloniaFact]
    public void ANarrowWindowShowsOnlyTheIconsOfTheNavigation()
    {
        var (window, _) = ShowWindow();
        var navigation = window.FindControl<FANavigationView>("Navigation")!;
        Assert.True(navigation.IsPaneOpen);
        var page = window.GetVisualDescendants().OfType<SoundboardPage>().Single();

        window.Width = 700;
        Dispatcher.UIThread.RunJobs();

        Assert.False(navigation.IsPaneOpen);
        Assert.True(page.Bounds.Width > 600);
        Assert.All(NavigationItems(window), item => Assert.True(item.IsEffectivelyVisible));
        window.Close();
    }

    [AvaloniaFact]
    public void TheTitleBarShowsTheAppNameAndIsADragArea()
    {
        var (window, _) = ShowWindow();
        var titleBar = window.FindControl<Grid>("TitleBar")!;

        Assert.Contains(titleBar.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "SoundNation");
        Assert.Equal(WindowDecorationsElementRole.TitleBar, Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(titleBar));
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        window.Close();
    }

    [AvaloniaFact]
    public void WithoutMicaTheWindowHasASolidBackground()
    {
        var (window, _) = ShowWindow();

        // The headless platform has no Mica, as on Windows 10 or in low-impact mode.
        Assert.NotEqual(WindowTransparencyLevel.Mica, window.ActualTransparencyLevel);
        var background = Assert.IsAssignableFrom<ISolidColorBrush>(window.Background);
        Assert.Equal(255, background.Color.A);
        Assert.Contains(WindowTransparencyLevel.Mica, window.TransparencyLevelHint);
        window.Close();
    }

    private static (MainWindow Window, MainWindowViewModel ViewModel) ShowWindow()
    {
        var viewModel = TestViewModels.MainWindow();
        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, viewModel);
    }

    private static IEnumerable<NavigationItem> NavigationItems(MainWindow window)
    {
        var navigation = window.FindControl<FANavigationView>("Navigation")!;
        return navigation.MenuItems.Concat(navigation.FooterMenuItems).OfType<NavigationItem>();
    }

    private static string? SelectedItem(MainWindow window) =>
        (window.FindControl<FANavigationView>("Navigation")!.SelectedItem as NavigationItem)?.Content as string;

    private static AutomationPeer Peer(Control control) => ControlAutomationPeer.CreatePeerForElement(control);

    private static NavigationItem SelectThroughAutomation(MainWindow window, string name)
    {
        var item = NavigationItems(window).Single(candidate => (string)candidate.Content! == name);
        Peer(item).GetProvider<ISelectionItemProvider>()!.Select();
        Dispatcher.UIThread.RunJobs();
        return item;
    }

    private static FANavigationViewItem? Focused(MainWindow window) =>
        window.FocusManager?.GetFocusedElement() as FANavigationViewItem;

    private static void Press(MainWindow window, Key key, PhysicalKey physicalKey)
    {
        window.KeyPress(key, RawInputModifiers.None, physicalKey, keySymbol: null);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, keySymbol: null);
        Dispatcher.UIThread.RunJobs();
    }
}
