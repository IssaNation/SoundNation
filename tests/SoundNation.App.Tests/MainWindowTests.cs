using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core;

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

    private static (MainWindow Window, MainWindowViewModel ViewModel) ShowWindow()
    {
        var viewModel = new MainWindowViewModel(
            new AppInfo("SoundNation", "0.0.1", sourceRevision: null),
            new FakeAudioDeviceCatalog(Headphones, Microphone));
        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, viewModel);
    }
}
