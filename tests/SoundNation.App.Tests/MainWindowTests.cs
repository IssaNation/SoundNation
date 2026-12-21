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
using SoundNation.Audio;

namespace SoundNation.App.Tests;

public sealed class MainWindowTests
{
    private static readonly string[] ExpectedNavigation = ["Mixer", "Soundboard", "Microphone", "Devices", "Settings"];

    private static readonly AudioDeviceInfo Headphones =
        new("{0.0.0.00000000}.{headphones}", "Headphones", AudioDeviceDirection.Render, 48000, 2);

    private static readonly AudioDeviceInfo Microphone =
        new("{0.0.1.00000000}.{microphone}", "Microphone", AudioDeviceDirection.Capture, 48000, 1);

    public static TheoryData<string, Type, Type> Pages => new()
    {
        { "Mixer", typeof(MixerPageViewModel), typeof(MixerPage) },
        { "Soundboard", typeof(SoundboardPageViewModel), typeof(SoundboardPage) },
        { "Microphone", typeof(MicrophonePageViewModel), typeof(MicrophonePage) },
        { "Devices", typeof(DevicesPageViewModel), typeof(DevicesPage) },
        { "Settings", typeof(SettingsPageViewModel), typeof(SettingsPage) },
    };

    [AvaloniaFact]
    public void TheWindowHasTheFiveNavigationItemsInOrder()
    {
        var (window, _) = ShowWindow();

        var labels = NavigationItems(window).Select(item => item.Content as string);

        Assert.Equal(ExpectedNavigation, labels);
        window.Close();
    }

    [AvaloniaFact]
    public void TheFiveNavigationItemsAreOnScreen()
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
    public void TheMixerPageShowsAtStart()
    {
        var (window, viewModel) = ShowWindow();

        Assert.IsType<MixerPageViewModel>(viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants().OfType<MixerPage>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task SelectingSettingsShowsTheVersionAndTheDevices()
    {
        var (window, viewModel) = ShowWindow();
        var navigation = window.FindControl<FANavigationView>("Navigation")!;

        navigation.SelectedItem = navigation.FooterMenuItems.OfType<FANavigationViewItem>().Single();
        var settings = Assert.IsType<SettingsPageViewModel>(viewModel.CurrentPage);
        await settings.RefreshDevicesCommand.ExecutionTask!;
        Dispatcher.UIThread.RunJobs();

        var page = Assert.Single(window.GetVisualDescendants().OfType<SettingsPage>());
        Assert.Equal("0.0.1", settings.Version);
        Assert.Equal(1, page.FindControl<ItemsControl>("PlaybackList")!.ItemCount);
        Assert.Equal(1, page.FindControl<ItemsControl>("RecordingList")!.ItemCount);
        window.Close();
    }

    // Regression: SelectionItem.Select from a screen reader or other UI Automation client did not
    // change the page, because the stock item's automation peer looks for a ListBox-like parent.
    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public void UIAutomationSelectSwitchesToThePage(string name, Type viewModelType, Type viewType)
    {
        var (window, viewModel) = ShowWindow();
        // Start somewhere else, so selecting the Mixer is a change too.
        SelectThroughAutomation(window, name == "Devices" ? "Soundboard" : "Devices");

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
    public void ThePaneToggleButtonIsNamedAfterWhatItDoes()
    {
        var (window, _) = ShowWindow();
        var toggle = PaneToggleButton(window);

        // FluentAvalonia's own tooltip text, which follows the pane's state.
        var whenOpen = Peer(toggle).GetName();
        Assert.False(string.IsNullOrWhiteSpace(whenOpen));
        Assert.Equal(ToolTip.GetTip(toggle), whenOpen);
        Assert.True(toggle.IsEffectivelyVisible);

        Peer(toggle).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();

        Assert.False(window.FindControl<FANavigationView>("Navigation")!.IsPaneOpen);
        Assert.NotEqual(whenOpen, Peer(toggle).GetName());
        Assert.Equal(ToolTip.GetTip(toggle), Peer(toggle).GetName());
        window.Close();
    }

    [AvaloniaFact]
    public void TabReachesTheNavigationAndArrowsWithEnterSwitchPages()
    {
        var (window, viewModel) = ShowWindow();

        var focused = TabToTheMixerItem(window);
        Assert.Equal("Mixer", focused.Content);

        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal("Soundboard", Focused(window)?.Content);
        Assert.IsType<MixerPageViewModel>(viewModel.CurrentPage);

        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.IsType<SoundboardPageViewModel>(viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants().OfType<SoundboardPage>());

        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Press(window, Key.Up, PhysicalKey.ArrowUp);
        Assert.Equal("Microphone", Focused(window)?.Content);

        Press(window, Key.Space, PhysicalKey.Space);
        Assert.IsType<MicrophonePageViewModel>(viewModel.CurrentPage);
        window.Close();
    }

    [AvaloniaFact]
    public void TabMovesFromThePagesToTheSettingsItemAndEnterOpensIt()
    {
        // As in WinUI's navigation view, the menu items and the footer items are one tab stop each;
        // the arrow keys move within them.
        var (window, viewModel) = ShowWindow();
        TabToTheMixerItem(window);

        Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Equal("Settings", Focused(window)?.Content);

        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.IsType<SettingsPageViewModel>(viewModel.CurrentPage);
        Assert.Single(window.GetVisualDescendants().OfType<SettingsPage>());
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
        var viewModel = TestViewModels.MainWindow(new FakeAudioDeviceCatalog(Headphones, Microphone));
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

    private static Button PaneToggleButton(MainWindow window) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "TogglePaneButton");

    private static FANavigationViewItem TabToTheMixerItem(MainWindow window)
    {
        // The first Tab stop is the navigation pane's toggle button, with its accessible name.
        Press(window, Key.Tab, PhysicalKey.Tab);
        var toggle = PaneToggleButton(window);
        Assert.Same(toggle, window.FocusManager?.GetFocusedElement());
        Assert.False(string.IsNullOrWhiteSpace(Peer(toggle).GetName()));

        // The second is the first page.
        Press(window, Key.Tab, PhysicalKey.Tab);
        var item = Assert.IsAssignableFrom<FANavigationViewItem>(window.FocusManager?.GetFocusedElement());
        Assert.Equal("Mixer", item.Content);
        return item;
    }

    private static void Press(MainWindow window, Key key, PhysicalKey physicalKey)
    {
        window.KeyPress(key, RawInputModifiers.None, physicalKey, keySymbol: null);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, keySymbol: null);
        Dispatcher.UIThread.RunJobs();
    }
}
