using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.Localization;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The microphone: on or off, which one, mute, level, voice changer, effects, hearing oneself, and what others hear of it right now.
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
        Device = new(services, EndpointRole.Microphone, Texts.Common_YourMicrophone);
        Changer = new(services);
        Voice = new(services);
    }

    /// <summary>Gets the list to choose the microphone from.</summary>
    public DeviceChooserViewModel Device { get; }

    /// <summary>Gets the voice changer.</summary>
    public VoiceChangerCardViewModel Changer { get; }

    /// <summary>Gets the effects on the voice.</summary>
    public VoiceEffectsCardViewModel Voice { get; }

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
    public string MuteText => !IsMuted ? Texts.Microphone_Mute
        : _services.Audio.IsOnlyForMe ? Texts.OnlyForMe_Muted
        : Texts.Microphone_Muted;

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

    /// <summary>Gets a value indicating whether <see cref="HearsSelf"/> makes a difference now.</summary>
    public bool CanChooseHearsSelf => !_services.Audio.IsOnlyForMe;

    /// <summary>Gets what hearing oneself means, or why it cannot be chosen now.</summary>
    public string HearsSelfHint => CanChooseHearsSelf ? Texts.Microphone_HearYourselfHint : Texts.OnlyForMe_HearYourself;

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
        _services.VoiceChanging.Changed += OnChanged;
        _poll = _services.Poll.Register(frame =>
        {
            Peak = frame.Microphone;
            Voice.ShowGate(frame.Gate);
        });
        Changer.Open();
        Voice.Open();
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
        _services.VoiceChanging.Changed -= OnChanged;
        Changer.Close();
        Voice.Close();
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
        OnPropertyChanged(nameof(CanChooseHearsSelf));
        OnPropertyChanged(nameof(HearsSelfHint));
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
        if (_services.Audio.IsOnlyForMe)
        {
            return (mix.Level > 0 ? Texts.OnlyForMe_On : Texts.OnlyForMe_NoLevel, false, false);
        }

        if (!IsOn)
        {
            return (Texts.Microphone_HeardOff, false, false);
        }

        // The microphone is closed while the voice changer has no engine or no voice. That is said further down.
        var changer = _services.VoiceChanging;
        var microphone = _services.Audio.GetStatus(EndpointRole.Microphone);
        if (microphone.State != EndpointState.Running && !(changer.IsOn && microphone.Problem == EndpointProblem.VoiceSourceNone))
        {
            return (Texts.Microphone_HeardNotRunning, false, false);
        }

        if (mix.Muted)
        {
            return (Texts.Microphone_HeardMuted, false, false);
        }

        if (mix.Level * mix.Others == 0)
        {
            return (Texts.Microphone_HeardNoLevel, false, false);
        }

        if (others.State != EndpointState.Running)
        {
            return (
                others.Problem == EndpointProblem.NotSelected
                    ? Texts.Microphone_HeardNoDevice
                    : Texts.Microphone_HeardDeviceNotRunning.With(others.DeviceName ?? Texts.Microphone_TheirDevice),
                false,
                true);
        }

        // Before a sound that silences the microphone for a moment: this lasts, or the user has to do something.
        if (changer is { IsOn: true, State: not VoiceChangingState.Ready })
        {
            return (changer.State.NeedsUser() ? Texts.Microphone_HeardChangerFailed : Texts.Microphone_HeardChangerLoading, false, false);
        }

        if (microphone.Problem != EndpointProblem.None)
        {
            // It is open, but the engine keeps it from others. The device's own line says why.
            return (Texts.Microphone_HeardChecking, false, false);
        }

        if (_services.Audio.SilencedBySound)
        {
            return (Texts.Microphone_HeardSilenced, false, false);
        }

        var text = !changer.IsOn ? Texts.Microphone_Heard : changer.HasGaps ? Texts.Microphone_HeardGaps : Texts.Microphone_HeardChanged;
        return (text.With(others.DeviceName), true, false);
    }

    [RelayCommand]
    private void OpenDevicesPage() => _services.NavigateTo(AppPage.Devices);
}
