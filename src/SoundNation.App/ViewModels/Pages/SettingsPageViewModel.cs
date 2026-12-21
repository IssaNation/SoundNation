using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// Settings: how the window behaves and is drawn, the version, and the audio devices Windows
/// reports (which proves the UI, core and audio layers are wired together).
/// </summary>
internal sealed partial class SettingsPageViewModel : PageViewModel, IDisposable
{
    private readonly IAudioDeviceCatalog _deviceCatalog;
    private readonly SettingsService _settings;
    private readonly SynchronizationContext? _uiContext;
    private bool _devicesRequested;
    private bool _refreshAgain;

    public SettingsPageViewModel(AppInfo appInfo, IAudioDeviceCatalog deviceCatalog, SettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(appInfo);
        ArgumentNullException.ThrowIfNull(deviceCatalog);
        ArgumentNullException.ThrowIfNull(settings);

        ProductName = appInfo.ProductName;
        Version = appInfo.DisplayVersion;
        _settings = settings;
        CloseToTray = settings.Current.CloseToTray;
        LowImpactMode = settings.Current.LowImpactMode;
        _deviceCatalog = deviceCatalog;
        // Device notifications arrive on a Windows audio thread; the lists must change on the UI thread.
        _uiContext = SynchronizationContext.Current;
        _deviceCatalog.DevicesChanged += OnDevicesChanged;
    }

    public string ProductName { get; }

    public string Version { get; }

    /// <summary>
    /// Gets or sets a value indicating whether closing the window keeps the app running in the
    /// notification area. Saved as soon as it changes.
    /// </summary>
    [ObservableProperty]
    public partial bool CloseToTray { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the window is drawn on the CPU instead of the GPU.
    /// Saved as soon as it changes; takes effect at the next start.
    /// </summary>
    [ObservableProperty]
    public partial bool LowImpactMode { get; set; }

    /// <summary>
    /// Gets an explanation when a setting could not be saved, or <see langword="null"/>.
    /// </summary>
    [ObservableProperty]
    public partial string? SettingsStatus { get; private set; }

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

    partial void OnCloseToTrayChanged(bool value) => _ = SaveAsync(settings => settings with { CloseToTray = value });

    partial void OnLowImpactModeChanged(bool value) => _ = SaveAsync(settings => settings with { LowImpactMode = value });

    private async Task SaveAsync(Func<AppSettings, AppSettings> change)
    {
        try
        {
            await _settings.UpdateAsync(change);
            SettingsStatus = null;
        }
        catch (IOException ex)
        {
            SettingsStatus = $"The setting could not be saved: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            SettingsStatus = $"The setting could not be saved: {ex.Message}";
        }
    }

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
