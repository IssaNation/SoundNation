using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Profiles;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Outputs;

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
    private bool _isRefreshing;

    /// <param name="services">The app's services.</param>
    /// <param name="openWindow">Shows the main window, with a page or with the one it has.</param>
    public FlyoutViewModel(AppServices services, Action<AppPage?> openWindow)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(openWindow);

        _services = services;
        _openWindow = openWindow;
        Profile = new(services.Profiles);
        Channels = [.. Enum.GetValues<MixerChannel>().Select(channel => new FlyoutChannel(services.Mixer, channel))];
    }

    public IReadOnlyList<FlyoutChannel> Channels { get; }

    /// <summary>Gets the list of profiles.</summary>
    public ProfileChoiceViewModel Profile { get; }

    /// <summary>Gets the devices of the user's order, and the one in use if it is another one. Empty without an order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutputs))]
    public partial IReadOnlyList<FlyoutOutput> Outputs { get; private set; } = [];

    public bool HasOutputs => Outputs.Count > 0;

    /// <summary>Gets or sets the device Windows plays to. Another choice switches to it.</summary>
    [ObservableProperty]
    public partial FlyoutOutput? Output { get; set; }

    /// <summary>Gets a value indicating whether to say where the user hears SoundNation: unless the choice above says it already.</summary>
    public bool HasDeviceText => !HasOutputs
        || _services.Audio.GetAdvice(EndpointRole.Me).Severity != Severity.None
        || !OutputSwitch.IsSame(_services.Settings.Current.Audio.Me?.DeviceId, _services.Outputs.CurrentId);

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
            Profile.Open();
            _services.Mixer.Changed += OnChanged;
            _services.Audio.Changed += OnChanged;
            _services.Audio.StatusChanged += OnChanged;
            _services.Settings.Changed += OnChanged;
            _services.Outputs.Changed += OnChanged;
            OnChanged(this, EventArgs.Empty);
            if (HasOutputs && !_services.Devices.IsRead)
            {
                _ = _services.Devices.Load();
            }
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
            Profile.Close();
            _services.Mixer.Changed -= OnChanged;
            _services.Audio.Changed -= OnChanged;
            _services.Audio.StatusChanged -= OnChanged;
            _services.Settings.Changed -= OnChanged;
            _services.Outputs.Changed -= OnChanged;
        }
    }

    [RelayCommand]
    private void OpenMixer() => _openWindow(AppPage.Mixer);

    [RelayCommand]
    private void OpenApp() => _openWindow(null);

    private void OnChanged(object? sender, EventArgs e)
    {
        RefreshOutputs();

        // Everything else here follows from the services.
        OnPropertyChanged(string.Empty);
        foreach (var channel in Channels)
        {
            channel.Refresh();
        }
    }

    partial void OnOutputChanged(FlyoutOutput? value)
    {
        // The list sets null while its lines change.
        if (!_isRefreshing && value is { CanUse: true })
        {
            _services.Outputs.SwitchTo(value.Id, OutputReason.Elsewhere);
        }
    }

    private void RefreshOutputs()
    {
        _isRefreshing = true;
        var current = _services.Outputs.CurrentId;
        var outputs = _services.Outputs.GetOrder().Select(entry => new FlyoutOutput(
            entry.Id,
            entry.State == OutputState.Absent ? Texts.Device_Absent.With(entry.Name) : entry.Name,
            CanUse: entry.State is OutputState.Ready or OutputState.InUse)).ToList();
        if (outputs.Count > 0 && !outputs.Exists(output => OutputSwitch.IsSame(output.Id, current))
            && _services.Devices.Playback.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, current)) is { } other)
        {
            outputs.Add(new(other.Id, _services.DeviceNames.Of(other.Id, other.Name), CanUse: true));
        }

        if (!outputs.SequenceEqual(Outputs))
        {
            Outputs = outputs;
        }

        Output = outputs.Find(output => OutputSwitch.IsSame(output.Id, current));
        _isRefreshing = false;
    }
}

/// <summary>
/// One device to switch to.
/// </summary>
/// <param name="Id">The device's ID.</param>
/// <param name="Name">What to show.</param>
/// <param name="CanUse">Whether it can be switched to now.</param>
internal sealed record FlyoutOutput(string Id, string Name, bool CanUse)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}
