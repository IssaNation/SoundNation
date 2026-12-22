using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Shell;

/// <summary>
/// The mixer in short, for the small window at the tray icon.
/// </summary>
/// <remarks>It follows the services only between <see cref="Open"/> and <see cref="Close"/>.</remarks>
internal sealed partial class FlyoutViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly Action<AppPage?> _openWindow;
    private bool _isOpen;

    /// <param name="services">The app's services.</param>
    /// <param name="openWindow">Shows the main window, with a page or with the one it has.</param>
    public FlyoutViewModel(AppServices services, Action<AppPage?> openWindow)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(openWindow);

        _services = services;
        _openWindow = openWindow;
        Channels = [.. Enum.GetValues<MixerChannel>().Select(channel => new FlyoutChannel(services.Mixer, channel))];
    }

    public IReadOnlyList<FlyoutChannel> Channels { get; }

    /// <summary>Gets on which device the user hears sounds, or why on none, as a sentence.</summary>
    public string DeviceText => _services.Audio.GetAdvice(EndpointRole.Me).Text is var text && text != Texts.Device_NotInUse
        ? text

        // Which device is meant is clear only on a page about it.
        : Texts.Flyout_NoDevice;

    /// <summary>Gets or sets the balance, from -100 to 100.</summary>
    public double Balance
    {
        get => _services.Mixer.State.Balance;
        set
        {
            // The slider also writes back what it was just told to show.
            if ((int)Math.Round(value) is var balance && balance != _services.Mixer.State.Balance)
            {
                _services.Mixer.SetBalance(balance);
            }
        }
    }

    public string BalanceText => IndicatorContent.DescribeBalance(_services.Mixer.State.Balance);

    /// <summary>Gets a value indicating whether the faders do anything.</summary>
    public bool IsWorking => _services.Mixer.State.Problem == MixerProblem.None;

    /// <summary>Gets why they do not, or <see langword="null"/>.</summary>
    public string? Problem => _services.Mixer.State.Problem switch
    {
        MixerProblem.None => null,
        MixerProblem.NoJournal => Texts.Flyout_NoJournal,
        _ => Texts.Flyout_NoAccess,
    };

    public bool IsMicrophoneMuted
    {
        get => _services.Audio.Microphone.Muted;
        set
        {
            if (value != IsMicrophoneMuted)
            {
                _services.Audio.SetMuted(EngineChannel.Microphone, value);
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the microphone can be muted. One that is off is silent already, and one that is
    /// being tried is always muted.
    /// </summary>
    public bool CanMuteMicrophone => _services.Audio is { IsMicrophoneOn: true, Trial: null };

    public bool IsAllMuted
    {
        get => _services.Mixer.State.IsAllMuted;
        set
        {
            if (value != IsAllMuted)
            {
                _services.Mixer.SetAllMuted(value);
            }
        }
    }

    /// <summary>Gets what is true of the microphone while everything is muted, or <see langword="null"/>.</summary>
    public string? MicrophoneNote => !IsAllMuted ? null
        : IsMicrophoneMuted ? Texts.Flyout_MicrophoneStays
        : _services.Audio.IsMicrophoneOn ? Texts.Mixer_AllMutedMicrophoneOn
        : null;

    public string OpenAppText => Texts.Tray_Open.With(_services.Info.ProductName);

    /// <summary>
    /// Begins to follow the services.
    /// </summary>
    public void Open()
    {
        if (!_isOpen)
        {
            _isOpen = true;
            _services.Mixer.Changed += OnChanged;
            _services.Audio.Changed += OnChanged;
            _services.Audio.StatusChanged += OnChanged;
            _services.Settings.Changed += OnChanged;
            OnChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Lets go of the services.
    /// </summary>
    public void Close()
    {
        if (_isOpen)
        {
            _isOpen = false;
            _services.Mixer.Changed -= OnChanged;
            _services.Audio.Changed -= OnChanged;
            _services.Audio.StatusChanged -= OnChanged;
            _services.Settings.Changed -= OnChanged;
        }
    }

    [RelayCommand]
    private void OpenMixer() => _openWindow(AppPage.Mixer);

    [RelayCommand]
    private void OpenApp() => _openWindow(null);

    private void OnChanged(object? sender, EventArgs e)
    {
        // Everything here follows from the services.
        OnPropertyChanged(string.Empty);
        foreach (var channel in Channels)
        {
            channel.Refresh();
        }
    }
}
