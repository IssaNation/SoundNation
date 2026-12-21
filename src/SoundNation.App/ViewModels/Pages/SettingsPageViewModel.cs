using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.Audio;
using SoundNation.Core;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// Settings. For now it shows the version and the audio devices Windows reports, which proves the
/// UI, core and audio layers are wired together.
/// </summary>
internal sealed partial class SettingsPageViewModel : PageViewModel, IDisposable
{
    private readonly IAudioDeviceCatalog _deviceCatalog;
    private readonly SynchronizationContext? _uiContext;
    private bool _devicesRequested;
    private bool _refreshAgain;

    public SettingsPageViewModel(AppInfo appInfo, IAudioDeviceCatalog deviceCatalog)
    {
        ArgumentNullException.ThrowIfNull(appInfo);
        ArgumentNullException.ThrowIfNull(deviceCatalog);

        ProductName = appInfo.ProductName;
        Version = appInfo.DisplayVersion;
        _deviceCatalog = deviceCatalog;
        // Device notifications arrive on a Windows audio thread; the lists must change on the UI thread.
        _uiContext = SynchronizationContext.Current;
        _deviceCatalog.DevicesChanged += OnDevicesChanged;
    }

    public string ProductName { get; }

    public string Version { get; }

    [ObservableProperty]
    public partial IReadOnlyList<AudioDeviceInfo> PlaybackDevices { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AudioDeviceInfo> RecordingDevices { get; private set; } = [];

    [ObservableProperty]
    public partial string? DeviceStatus { get; private set; }

    public override void OnNavigatedTo()
    {
        if (!_devicesRequested)
        {
            _devicesRequested = true;
            RefreshDevicesCommand.Execute(null);
        }
    }

    public void Dispose() => _deviceCatalog.DevicesChanged -= OnDevicesChanged;

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        DeviceStatus = "Looking for audio devices...";
        do
        {
            _refreshAgain = false;
            // Listing endpoints is a COM round trip per device; keep it off the UI thread.
            var devices = await Task.Run(_deviceCatalog.Enumerate);
            PlaybackDevices = [.. devices.Where(device => device.Direction == AudioDeviceDirection.Render)];
            RecordingDevices = [.. devices.Where(device => device.Direction == AudioDeviceDirection.Capture)];
            DeviceStatus = devices.Count == 0
                ? "No audio devices found. Check that the Windows Audio service is running."
                : null;
        }
        while (_refreshAgain);
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        if (_uiContext is null)
        {
            RefreshOnChange();
        }
        else
        {
            _uiContext.Post(static state => ((SettingsPageViewModel)state!).RefreshOnChange(), this);
        }
    }

    private void RefreshOnChange()
    {
        if (!_devicesRequested)
        {
            return;
        }

        // Plugging in a headset raises several notifications in a row. A refresh already in
        // progress runs once more instead of a second refresh starting alongside it.
        if (RefreshDevicesCommand.IsRunning)
        {
            _refreshAgain = true;
        }
        else
        {
            RefreshDevicesCommand.Execute(null);
        }
    }
}
