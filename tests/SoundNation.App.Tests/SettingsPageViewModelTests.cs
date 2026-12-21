using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;
using SoundNation.Core;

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
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog());

        Assert.Equal("SoundNation", settings.ProductName);
        Assert.Equal("1.2.3 (4dd23af)", settings.Version);
    }

    [Fact]
    public void DevicesAreNotListedBeforeThePageIsShown()
    {
        var catalog = new FakeAudioDeviceCatalog(Headphones);
        using var settings = new SettingsPageViewModel(Info, catalog);

        catalog.RaiseDevicesChanged();

        Assert.Equal(0, catalog.EnumerateCalls);
    }

    [Fact]
    public async Task ShowingThePageListsPlaybackAndRecordingDevicesSeparately()
    {
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog(Headphones, Microphone, Cable));

        settings.OnNavigatedTo();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        Assert.Equal([Headphones, Cable], settings.PlaybackDevices);
        Assert.Equal([Microphone], settings.RecordingDevices);
        Assert.Null(settings.DeviceStatus);
    }

    [Fact]
    public async Task NoDevicesShowsAnExplanationInsteadOfAnEmptyList()
    {
        using var settings = new SettingsPageViewModel(Info, new FakeAudioDeviceCatalog());

        settings.OnNavigatedTo();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        Assert.Empty(settings.PlaybackDevices);
        Assert.NotNull(settings.DeviceStatus);
    }

    [Fact]
    public async Task ADeviceChangeRefreshesTheLists()
    {
        var catalog = new FakeAudioDeviceCatalog(Headphones);
        using var settings = new SettingsPageViewModel(Info, catalog);
        settings.OnNavigatedTo();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        catalog.Devices = [Headphones, Microphone];
        catalog.RaiseDevicesChanged();
        await settings.RefreshDevicesCommand.ExecutionTask!;

        Assert.Equal([Microphone], settings.RecordingDevices);
    }
}
