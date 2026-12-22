using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The microphone: on or off, which one, mute, level, hearing oneself, and what others hear of it right now.
/// </summary>
internal sealed partial class MicrophonePageViewModel : PageViewModel
{
    private readonly AppServices _services;
    private IDisposable? _poll;

    // Not only whether the level is above 0, or the slider would vanish under the user's finger at 0.
    private bool _hearsSelf;

    // The last level that _hearsSelf goes with. A hotkey can set another one while the page is open.
    private double _ownLevel;

    public MicrophonePageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Device = new(services, EndpointRole.Microphone, "Your microphone");
    }

    /// <summary>Gets the list to choose the microphone from.</summary>
    public DeviceChooserViewModel Device { get; }

    /// <summary>Gets or sets a value indicating whether the microphone is used. Off closes its device.</summary>
    public bool IsOn
    {
        get => _services.Audio.IsMicrophoneOn;
        set => _services.Audio.SetMicrophoneOn(value);
    }

    /// <summary>Gets or sets a value indicating whether the microphone is muted.</summary>
    public bool IsMuted
    {
        get => _services.Audio.Microphone.Muted;
        set => _services.Audio.SetMuted(EngineChannel.Microphone, value);
    }

    /// <summary>Gets the words on the mute button.</summary>
    public string MuteText => IsMuted ? "Muted. Press to unmute" : "Mute";

    /// <summary>Gets or sets the level.</summary>
    public double Level
    {
        get => _services.Audio.Microphone.Level;
        set => _services.Audio.SetLevel(EngineChannel.Microphone, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the user hears their own microphone.
    /// </summary>
    public bool HearsSelf
    {
        get => _hearsSelf;
        set
        {
            if (SetProperty(ref _hearsSelf, value))
            {
                OwnLevel = value ? 1 : 0;
            }
        }
    }

    /// <summary>Gets or sets how loud the user hears themselves.</summary>
    public double OwnLevel
    {
        get => _services.Audio.Microphone.Me;
        set
        {
            _ownLevel = value;
            _services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, value);
        }
    }

    /// <summary>Gets the peak of the microphone, before its level and mute.</summary>
    [ObservableProperty]
    public partial double Peak { get; private set; }

    /// <summary>Gets the state of the device in words.</summary>
    public EndpointAdvice? Status => Device.Status;

    /// <summary>Gets a sentence on what others hear of the user right now.</summary>
    [ObservableProperty]
    public partial string? OthersHear { get; private set; }

    /// <summary>Gets a value indicating whether others hear the user right now.</summary>
    [ObservableProperty]
    public partial bool IsHeard { get; private set; }

    /// <summary>Gets a value indicating whether the reason others hear nothing is on the Devices page.</summary>
    [ObservableProperty]
    public partial bool NeedsOthers { get; private set; }

    public override void OnNavigatedTo()
    {
        _services.Devices.Changed += OnChanged;
        _services.Audio.Changed += OnChanged;
        _services.Audio.StatusChanged += OnChanged;
        _services.Settings.Changed += OnChanged;
        _poll = _services.Poll.Register(frame => Peak = frame.Microphone);
        FollowOwnLevel();
        OnChanged(this, EventArgs.Empty);
        _ = _services.Devices.Load();
    }

    public override void OnNavigatedFrom()
    {
        _services.Devices.Changed -= OnChanged;
        _services.Audio.Changed -= OnChanged;
        _services.Audio.StatusChanged -= OnChanged;
        _services.Settings.Changed -= OnChanged;
        _poll?.Dispose();
        _poll = null;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        Device.Refresh();
        if (OwnLevel != _ownLevel)
        {
            FollowOwnLevel();
        }

        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(MuteText));
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(OwnLevel));
        OnPropertyChanged(nameof(Status));
        (OthersHear, IsHeard, NeedsOthers) = DescribeOthers();
    }

    private void FollowOwnLevel()
    {
        _ownLevel = OwnLevel;
        SetProperty(ref _hearsSelf, _ownLevel > 0, nameof(HearsSelf));
    }

    // The first reason counts: with the microphone off, nobody needs to hear about the cable.
    private (string Text, bool IsHeard, bool NeedsOthers) DescribeOthers()
    {
        var mix = _services.Audio.Microphone;
        var others = _services.Audio.GetStatus(EndpointRole.Others);
        if (!IsOn)
        {
            return ("Others do not hear you: your microphone is off.", false, false);
        }

        var microphone = _services.Audio.GetStatus(EndpointRole.Microphone);
        if (microphone.State != EndpointState.Running)
        {
            return ("Others do not hear you: your microphone is not running.", false, false);
        }

        if (mix.Muted)
        {
            return ("Others do not hear you: you are muted.", false, false);
        }

        if (mix.Level * mix.Others == 0)
        {
            return ("Others do not hear you: the level is at 0%.", false, false);
        }

        if (others.State != EndpointState.Running)
        {
            return (
                others.Problem == EndpointProblem.NotSelected
                    ? "Others do not hear you yet: no device is chosen for them."
                    : $"Others do not hear you: {others.DeviceName ?? "the device they hear"} is not running.",
                false,
                true);
        }

        if (microphone.Problem != EndpointProblem.None)
        {
            // It is open, but the engine keeps it from others. The device's own line says why.
            return ("Others do not hear you yet: your microphone is still being checked.", false, false);
        }

        if (_services.Audio.SilencedBySound)
        {
            return ("Others do not hear you while a sound plays that mutes your microphone.", false, false);
        }

        return ($"Others hear you now, through {others.DeviceName}.", true, false);
    }

    [RelayCommand]
    private void OpenDevicesPage() => _services.NavigateTo(AppPage.Devices);
}
