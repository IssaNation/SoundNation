using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;
using SoundNation.Core;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class SettingsPageViewModelTests
{
    private static readonly AppInfo Info = new("SoundNation", "1.2.3", "4dd23afc0ffee");

    private static readonly AudioDeviceInfo Headphones =
        new("{0.0.0.00000000}.{headphones}", "Headphones", AudioDeviceDirection.Render, 48000, 2);

    private static readonly AudioDeviceInfo Cable =
        new("{0.0.0.00000000}.{cable-input}", "CABLE Input", AudioDeviceDirection.Render, 48000, 2);

    private static readonly AudioDeviceInfo Microphone =
        new("{0.0.1.00000000}.{microphone}", "Microphone", AudioDeviceDirection.Capture, 48000, 1);

    [Fact]
    public void ShowsTheProductAndVersion()
    {
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(), TestViewModels.Settings());

        Assert.Equal("SoundNation", settings.ProductName);
        Assert.Equal("1.2.3 (4dd23af)", settings.Version);
    }

    [Fact]
    public void DevicesAreNotListedBeforeThePageIsShown()
    {
        var catalog = new FakeAudioDeviceCatalog(Headphones);
        using var settings = new SettingsPageViewModel(Info, catalog, TestViewModels.Settings());

        catalog.RaiseDevicesChanged();

        Assert.Equal(0, catalog.EnumerateCalls);
    }

    [Fact]
    public async Task ShowingThePageListsPlaybackAndRecordingDevicesSeparately()
    {
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(Headphones, Microphone, Cable), TestViewModels.Settings());

        settings.OnNavigatedTo();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        Assert.Equal([Headphones, Cable], settings.PlaybackDevices);
        Assert.Equal([Microphone], settings.RecordingDevices);
        Assert.Null(settings.DeviceStatus);
    }

    [Fact]
    public async Task NoDevicesShowsAnExplanationInsteadOfAnEmptyList()
    {
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(), TestViewModels.Settings());

        settings.OnNavigatedTo();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        Assert.Empty(settings.PlaybackDevices);
        Assert.NotNull(settings.DeviceStatus);
    }

    [Fact]
    public async Task ADeviceChangeRefreshesTheLists()
    {
        var catalog = new FakeAudioDeviceCatalog(Headphones);
        using var settings = new SettingsPageViewModel(Info, catalog, TestViewModels.Settings());
        settings.OnNavigatedTo();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        catalog.Devices = [Headphones, Microphone];
        catalog.RaiseDevicesChanged();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        Assert.Equal([Microphone], settings.RecordingDevices);
    }
    [Fact]
    public void TheWindowSwitchesShowTheCurrentSettings()
    {
        using var settings = new SettingsPageViewModel(
            Info, new FakeAudioDeviceCatalog(), TestViewModels.Settings(new AppSettings { CloseToTray = true, LowImpactMode = true }));

        Assert.True(settings.CloseToTray);
        Assert.True(settings.LowImpactMode);
        Assert.Null(settings.SettingsStatus);
    }

    [Fact]
    public async Task TurningOnCloseToTraySavesIt()
    {
        var store = new InMemorySettingsStore();
        var service = TestViewModels.Settings(store: store);
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(), service);

        settings.CloseToTray = true;
        await service.FlushAsync();

        Assert.True(service.Current.CloseToTray);
        Assert.True(store.Stored.CloseToTray);
        Assert.False(store.Stored.LowImpactMode);
    }

    [Fact]
    public async Task TurningOnLowImpactModeSavesItForTheNextStart()
    {
        var store = new InMemorySettingsStore();
        var service = TestViewModels.Settings(store: store);
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(), service);

        settings.LowImpactMode = true;
        await service.FlushAsync();

        Assert.True(store.Stored.LowImpactMode);
        // The running app keeps the rendering mode it started with.
        Assert.False(service.AtStartup.LowImpactMode);
    }

    // Runs on Avalonia's UI thread, as the page does, so the page's own continuation can be run here.
    [AvaloniaFact]
    public async Task ASettingThatCannotBeSavedSaysSo()
    {
        var store = new InMemorySettingsStore { FailWith = new UnauthorizedAccessException("Access is denied.") };
        var service = TestViewModels.Settings(store: store);
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(), service);

        settings.CloseToTray = true;
        await service.FlushAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("could not be saved", settings.SettingsStatus, StringComparison.Ordinal);
        Assert.True(service.Current.CloseToTray);
    }
}
