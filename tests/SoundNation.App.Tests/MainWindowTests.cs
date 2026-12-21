using Avalonia.Controls;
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

    [AvaloniaFact]
    public void TheWindowHasTheFiveNavigationItemsInOrder()
    {
        var (window, _) = ShowWindow();

        var navigation = window.FindControl<FANavigationView>("Navigation")!;
        var labels = navigation.MenuItems
            .Concat(navigation.FooterMenuItems)
            .OfType<FANavigationViewItem>()
            .Select(item => item.Content as string);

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
}
