using System.Security;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Platform.Windows.Startup;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// "Start with Windows" on the Settings page. It shows what the registry says at the moment, whatever was chosen
/// here before, because Windows and other copies of the app can change it too.
/// </summary>
internal sealed partial class StartupSettingsViewModel : ViewModelBase
{
    private static readonly Uri StartupApps = new("ms-settings:startupapps");

    private readonly AppServices _services;
    private StartupEntry _entry;

    // Set when Windows refused a change, until the next one works.
    private bool _hasFailed;

    public StartupSettingsViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets a value indicating whether the switch can be used. If not, <see cref="Note"/> says why.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; private set; }

    /// <summary>Gets or sets a value indicating whether this copy starts with Windows.</summary>
    public bool IsOn
    {
        get => _entry.IsOn;
        set
        {
            if (value != _entry.IsOn && CanChange)
            {
                Change(startup =>
                {
                    if (value)
                    {
                        startup.TurnOn(_services.Settings.Current.EffectiveStartHidden);
                    }
                    else
                    {
                        startup.TurnOff();
                    }
                });
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether it starts without a window.</summary>
    public bool IsHidden
    {
        get => _entry.IsOn ? _entry.IsHidden : _services.Settings.Current.EffectiveStartHidden;
        set
        {
            if (value != IsHidden && CanChange && _entry.IsOn)
            {
                Change(startup =>
                {
                    // Another copy may have taken the entry while the page was open.
                    if (startup.Read().IsOn)
                    {
                        _services.Settings.Save(settings => settings with { StartHidden = value });
                        startup.TurnOn(value);
                    }
                });
            }
        }
    }

    /// <summary>Gets what the user should know, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>Gets a value indicating whether only Windows' own settings can make it start.</summary>
    [ObservableProperty]
    public partial bool IsTurnedOffInWindows { get; private set; }

    /// <summary>
    /// Reads the registry again. Called when the page is shown and when the window becomes the active one: the user
    /// may come from Windows' settings.
    /// </summary>
    public void Refresh()
    {
        var isReadable = Try(startup => _entry = startup.Read());
        var isPathTooLong = _services.StartWithWindows.IsPathTooLong;
        CanChange = isReadable && !_services.IsElevated && !isPathTooLong;
        IsTurnedOffInWindows = isReadable && _entry.IsTurnedOffInWindows;
        Note = !isReadable ? Texts.Startup_NotReadable
            : _hasFailed ? Texts.Startup_NotChanged
            : _services.IsElevated ? Texts.Startup_Elevated
            : isPathTooLong ? Texts.Startup_PathTooLong
            : _entry.OtherCommand is { } other ? Texts.Startup_OtherCopy.With(other)
            : _entry.IsTurnedOffInWindows ? Texts.Startup_OffInWindows
            : null;
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(IsHidden));
    }

    [RelayCommand]
    private async Task OpenWindowsSettingsAsync() => await _services.Dialogs.OpenAsync(StartupApps);

    private void Change(Action<StartWithWindows> change)
    {
        _hasFailed = !Try(change);
        Refresh();
    }

    private bool Try(Action<StartWithWindows> action)
    {
        try
        {
            action(_services.StartWithWindows);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            _services.Log.Write($"The registry entry for starting with Windows could not be used: {AppLog.Describe(exception)}.");
            return false;
        }
    }
}
