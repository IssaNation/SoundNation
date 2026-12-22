using SoundNation.App.Services;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// Settings: how the window behaves and is drawn, and the version. A setting is saved as soon as it changes;
/// the status strip says so when that fails.
/// </summary>
internal sealed class SettingsPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public SettingsPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    public string ProductName => _services.Info.ProductName;

    public string Version => _services.Info.DisplayVersion;

    /// <summary>
    /// Gets or sets a value indicating whether closing the window keeps the app running in the
    /// notification area.
    /// </summary>
    public bool CloseToTray
    {
        get => _services.Settings.Current.CloseToTray;
        set => _services.Settings.Save(settings => settings with { CloseToTray = value });
    }

    /// <summary>
    /// Gets or sets a value indicating whether the window is drawn on the CPU instead of the GPU.
    /// Takes effect at the next start.
    /// </summary>
    public bool LowImpactMode
    {
        get => _services.Settings.Current.LowImpactMode;
        set => _services.Settings.Save(settings => settings with { LowImpactMode = value });
    }

    public override void OnNavigatedTo()
    {
        _services.Settings.Changed += OnSettingsChanged;
        OnSettingsChanged(this, EventArgs.Empty);
    }

    public override void OnNavigatedFrom() => _services.Settings.Changed -= OnSettingsChanged;

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CloseToTray));
        OnPropertyChanged(nameof(LowImpactMode));
    }
}
