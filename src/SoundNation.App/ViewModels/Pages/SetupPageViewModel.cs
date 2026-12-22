using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Audio;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// What a new user sees first: four steps from "where do you hear sound" to the name to choose in Discord.
/// </summary>
/// <remarks>
/// <para>The choices are the setup's own until the last step saves them all at once. No device is opened before the
/// button that says so was pressed, and going to another step, leaving, and closing or minimising the window close it again.</para>
/// <para>When the setup is run again, the saved devices rest while it is open. So nobody hears the user or a sound
/// while they try things.</para>
/// </remarks>
internal sealed partial class SetupPageViewModel : PageViewModel
{
    // Quieter than speech close to a microphone, louder than the noise of a quiet room.
    private const float VoicePeak = 0.03f;

    private readonly AppServices _services;
    private bool _isShown;
    private IDisposable? _poll;

    // The device of step 1 is open for the test sound, and whether that still has to play.
    private bool _isHearing;
    private bool _isChimeDue;

    public SetupPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        Me = new(OnMeChanged);
        Microphone = new(OnMicrophoneChanged);
        Others = new(Update);
        Check = new(services);
        Check.RunningChanged += (_, _) => UpdateTrial();
    }

    /// <summary>Gets the device the user hears.</summary>
    public DevicePick Me { get; }

    /// <summary>Gets the microphone.</summary>
    public DevicePick Microphone { get; }

    /// <summary>Gets the device others hear.</summary>
    public DevicePick Others { get; }

    /// <summary>Gets the test of the cable.</summary>
    public CableCheckViewModel Check { get; }

    /// <summary>Gets the step that is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepText), nameof(Title), nameof(IsMeStep), nameof(IsMicrophoneStep), nameof(IsOthersStep), nameof(IsFinishStep))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial SetupStep Step { get; private set; }

    public bool IsMeStep => Step == SetupStep.Me;

    public bool IsMicrophoneStep => Step == SetupStep.Microphone;

    public bool IsOthersStep => Step == SetupStep.Others;

    public bool IsFinishStep => Step == SetupStep.Finish;

    /// <summary>Gets where the user is.</summary>
    public string StepText => $"Step {(int)Step + 1} of 4";

    /// <summary>Gets the question of this step.</summary>
    public string Title => Step switch
    {
        SetupStep.Me => "Where do you hear sound?",
        SetupStep.Microphone => "Should people hear your voice?",
        SetupStep.Others => "Who hears your sounds?",
        _ => IsForOthers ? "Now tell Discord or your game" : "That is all",
    };

    /// <summary>Gets a value indicating whether the setup was done before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SkipText))]
    public partial bool IsRunAgain { get; private set; }

    /// <summary>Gets the words for leaving without an answer.</summary>
    public string SkipText => IsRunAgain ? "Leave without changes" : "Skip for now";

    /// <summary>Gets what to know about the device the user hears, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? MeNote { get; private set; }

    /// <summary>Gets what became of the test sound.</summary>
    [ObservableProperty]
    public partial string? ChimeText { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether people should hear the user. <see langword="null"/> until the user
    /// has said so: this is never answered for them.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVoiceWanted), nameof(IsVoiceUnwanted))]
    public partial bool? WantsVoice { get; set; }

    /// <summary>Gets or sets a value indicating whether the answer is yes.</summary>
    public bool IsVoiceWanted
    {
        get => WantsVoice == true;
        set => WantsVoice = value ? true : WantsVoice;
    }

    /// <summary>Gets or sets a value indicating whether the answer is no.</summary>
    public bool IsVoiceUnwanted
    {
        get => WantsVoice == false;
        set => WantsVoice = value ? false : WantsVoice;
    }

    /// <summary>Gets a value indicating whether the microphone looks like that of a Bluetooth headset.</summary>
    [ObservableProperty]
    public partial bool IsBluetoothMicrophone { get; private set; }

    /// <summary>Gets a value indicating whether the microphone is open so that the user can see it work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicrophoneTestText))]
    [NotifyCanExecuteChangedFor(nameof(TestMicrophoneCommand))]
    public partial bool IsTestingMicrophone { get; private set; }

    /// <summary>Gets the words on the button that opens and closes the microphone.</summary>
    public string MicrophoneTestText => IsTestingMicrophone ? "Turn off" : "Turn on and test";

    /// <summary>Gets the peak of the microphone during its test.</summary>
    [ObservableProperty]
    public partial double MicrophonePeak { get; private set; }

    /// <summary>Gets what the test of the microphone shows.</summary>
    [ObservableProperty]
    public partial string? MicrophoneText { get; private set; }

    /// <summary>Gets the words for what helps when the microphone does not open, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? MicrophoneActionText { get; private set; }

    /// <summary>Gets or sets a value indicating whether people in a call or game should hear the sounds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnlyForMe), nameof(Title))]
    public partial bool IsForOthers { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether only the user hears the sounds.</summary>
    public bool IsOnlyForMe
    {
        get => !IsForOthers;
        set => IsForOthers = !value;
    }

    /// <summary>Gets a value indicating whether this PC has a known virtual cable.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCableMissing))]
    public partial bool HasCable { get; private set; }

    /// <summary>Gets a value indicating whether the devices were read and there is no known cable among them.</summary>
    public bool IsCableMissing => _services.Devices.IsLoaded && !HasCable;

    /// <summary>Gets what came of looking for a cable again.</summary>
    [ObservableProperty]
    public partial string? CableText { get; private set; }

    /// <summary>Gets why the device for others cannot be used, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? OthersProblem { get; private set; }

    /// <summary>Gets what to know about the device for others, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? OthersNote { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the last step asks about updates: when this copy can update itself and the
    /// user has not answered yet.
    /// </summary>
    [ObservableProperty]
    public partial bool AsksAboutUpdates { get; private set; }

    /// <summary>Gets or sets the answer about updates. It counts only once the user finishes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToldOfUpdates), nameof(IsUpdatedOnQuit), nameof(IsNeverUpdated))]
    public partial UpdateMode UpdateAnswer { get; set; } = UpdateMode.Notify;

    public bool IsToldOfUpdates
    {
        get => UpdateAnswer == UpdateMode.Notify;
        set => UpdateAnswer = value ? UpdateMode.Notify : UpdateAnswer;
    }

    public bool IsUpdatedOnQuit
    {
        get => UpdateAnswer == UpdateMode.Automatic;
        set => UpdateAnswer = value ? UpdateMode.Automatic : UpdateAnswer;
    }

    public bool IsNeverUpdated
    {
        get => UpdateAnswer == UpdateMode.Off;
        set => UpdateAnswer = value ? UpdateMode.Off : UpdateAnswer;
    }

    /// <summary>Gets a value indicating whether finishing makes people hear the user.</summary>
    public bool TurnsMicrophoneOn => WantsVoice == true && IsForOthers && Others.HasDevice && Microphone.HasDevice;

    /// <summary>Gets the words on the last button.</summary>
    public string FinishText => TurnsMicrophoneOn ? "Finish and turn on my microphone" : "Finish";

    /// <summary>Gets the lines that sum up the choices.</summary>
    public string MeSummary => Me.Name ?? "Nothing";

    public string OthersSummary => IsForOthers && Others.HasDevice ? Others.Name! : "Nothing: your sounds are only for you";

    public string MicrophoneSummary => TurnsMicrophoneOn
        ? $"{Microphone.Name}. People hear you once you finish."
        : WantsVoice == true ? "Off, because nobody else hears SoundNation" : "Off";

    public override void OnNavigatedTo()
    {
        _isShown = true;
        IsRunAgain = _services.Settings.Current.Setup.Completed;
        var audio = _services.Settings.Current.Audio;
        Me.Reset(audio.Me);
        Microphone.Reset(audio.Microphone);
        Others.Reset(audio.Others);

        // Asked again each time, also when the microphone is on already: the last step unmutes it.
        WantsVoice = null;
        IsForOthers = true;
        AsksAboutUpdates = _services.Updates is not null && _services.Settings.Current.Updates.Mode is null;
        UpdateAnswer = UpdateMode.Notify;
        CableText = null;
        ChimeText = null;
        MicrophoneText = null;
        Step = SetupStep.Me;
        _services.Devices.Changed += OnDevicesChanged;
        _services.Audio.StatusChanged += OnStatusChanged;
        OnDevicesChanged(this, EventArgs.Empty);
        UpdateTrial();
        _ = _services.Devices.Load();
    }

    public override void OnNavigatedFrom()
    {
        _services.Devices.Changed -= OnDevicesChanged;
        _services.Audio.StatusChanged -= OnStatusChanged;
        StopTests();
        _isShown = false;
        _services.Audio.Trial = null;
    }

    /// <summary>
    /// Closes every device that is open for a test. The view calls it too, when the window is minimised or hidden. A
    /// setup that is run again stays where it is then: the saved devices, a live microphone among them, must not come
    /// back while nobody sees it.
    /// </summary>
    public void StopTests()
    {
        _isHearing = false;
        _isChimeDue = false;
        ChimeText = null;
        StopMicrophone();
        Check.Cancel();
        UpdateTrial();
    }

    private bool CanGoBack() => Step != SetupStep.Me;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => GoTo(Step - 1);

    private bool CanGoNext() => Step switch
    {
        SetupStep.Me => Me.HasDevice,
        SetupStep.Microphone => WantsVoice == false || (WantsVoice == true && Microphone.HasDevice),
        SetupStep.Others => IsOnlyForMe || (Others.HasDevice && OthersProblem is null),
        _ => false,
    };

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next() => GoTo(Step + 1);

    private void GoTo(SetupStep step)
    {
        StopTests();
        MicrophoneText = null;
        CableText = null;
        Step = step;
        Update();
    }

    /// <summary>
    /// Leaves the setup. A first one leaves every device off; one that is run again changes nothing.
    /// </summary>
    [RelayCommand]
    private void Skip()
    {
        StopTests();
        if (!IsRunAgain)
        {
            _services.Settings.Save(settings => settings with
            {
                Audio = settings.Audio with { Me = null, Others = null, Microphone = null, VoiceSource = VoiceSourceChoice.None },
                Setup = settings.Setup with { Completed = true },
            });
        }

        _services.Audio.Trial = null;
        _services.NavigateTo(AppPage.Soundboard);
    }

    /// <summary>
    /// Saves all choices at once. Nothing was saved before.
    /// </summary>
    [RelayCommand]
    private void Finish()
    {
        if (Step != SetupStep.Finish)
        {
            return;
        }

        StopTests();
        var isHeard = TurnsMicrophoneOn;
        var others = IsForOthers ? Others.ToSetting() : null;
        var microphone = WantsVoice == true ? Microphone.ToSetting() : null;
        _services.Settings.Save(settings => settings with
        {
            Audio = settings.Audio with
            {
                Me = Me.ToSetting(),
                Others = others,
                Microphone = microphone ?? settings.Audio.Microphone,
                VoiceSource = isHeard ? VoiceSourceChoice.Microphone : VoiceSourceChoice.None,
                Channels = settings.Audio.Channels with
                {
                    // The one place besides the mute buttons that unmutes it, and only after the user's own yes.
                    Microphone = settings.Audio.Channels.Microphone with { Muted = !isHeard },
                },
            },
            Setup = settings.Setup with { Completed = true },
            Updates = AsksAboutUpdates ? settings.Updates with { Mode = UpdateAnswer } : settings.Updates,
        });
        _services.Audio.Trial = null;
        _services.NavigateTo(AppPage.Soundboard);
    }

    private bool CanPlayChime() => Me.Device is not null;

    [RelayCommand(CanExecute = nameof(CanPlayChime))]
    private void PlayChime()
    {
        if (!TestChime.IsLoudEnough(_services.Audio, AudioOutputs.Me))
        {
            ChimeText = "Your sounds are turned down for you. Turn up \"Me\" on the Soundboard page first.";
            return;
        }

        _isHearing = true;
        _isChimeDue = true;
        ChimeText = $"Opening {Me.Name}...";
        UpdateTrial();
        PlayDueChime();
    }

    private bool CanTestMicrophone() => IsTestingMicrophone || Microphone.Device is not null;

    /// <summary>
    /// Opens the microphone to show that it works, or closes it. It stays muted, so nobody hears it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanTestMicrophone))]
    private void TestMicrophone()
    {
        if (IsTestingMicrophone)
        {
            StopMicrophone();
            UpdateTrial();
            return;
        }

        if (Step != SetupStep.Microphone || WantsVoice != true)
        {
            return;
        }

        IsTestingMicrophone = true;
        MicrophoneText = null;
        UpdateTrial();
        _poll = _services.Poll.Register(OnFrame);
        ShowMicrophoneStatus();
    }

    [RelayCommand]
    private void ActOnMicrophone() =>
        _services.Do(EndpointRole.Microphone, _services.Audio.GetAdvice(EndpointRole.Microphone).Action);

    [RelayCommand]
    private Task OpenMakerPageAsync() => VirtualCable.OpenMakerPageAsync(_services);

    [RelayCommand]
    private async Task CheckAgainAsync()
    {
        CableText = "Looking for a cable...";
        await _services.Devices.Load();
        CableText = HasCable ? null : "There is still no virtual cable on this PC.";
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        var (playback, recording) = (_services.Devices.Playback, _services.Devices.Recording);
        var cable = KnownCables.FindPlaybackEnd(playback);
        HasCable = cable is not null;
        OnPropertyChanged(nameof(IsCableMissing));
        if (HasCable)
        {
            CableText = null;
        }

        // Windows' default device may be a cable, which is neither a headset nor a microphone.
        Me.Refresh(playback, playback.FirstOrDefault(device => device.IsDefault && !KnownCables.IsCable(device)));
        Microphone.Refresh(recording, recording.FirstOrDefault(device => device.IsDefault && !KnownCables.IsCable(device)));
        Others.Refresh(playback, cable);
        Update();
    }

    private void OnMeChanged()
    {
        // Another device is not opened before its own test.
        _isHearing = false;
        _isChimeDue = false;
        ChimeText = null;
        UpdateTrial();
        Update();
    }

    private void OnMicrophoneChanged()
    {
        StopMicrophone();
        MicrophoneText = null;
        var device = Microphone.Device;
        IsBluetoothMicrophone = device is not null
            && (device.SampleRate is > 0 and <= 16000 || device.Name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase));
        UpdateTrial();
        Update();
    }

    partial void OnWantsVoiceChanged(bool? value)
    {
        if (value != true)
        {
            StopMicrophone();
            UpdateTrial();
        }

        Update();
    }

    partial void OnIsForOthersChanged(bool value) => Update();

    // Everything that follows from the choices.
    private void Update()
    {
        MeNote = Me is { HasDevice: true, Device: null } && _services.Devices.IsLoaded
            ? $"{Me.Name} is not connected. Plug it in or turn it on, or choose another device."
            : null;
        (OthersProblem, OthersNote) = CheckOthers();
        Check.Refresh(Step == SetupStep.Finish && IsForOthers ? Others.Device : null);
        OnPropertyChanged(nameof(FinishText));
        OnPropertyChanged(nameof(TurnsMicrophoneOn));
        OnPropertyChanged(nameof(MeSummary));
        OnPropertyChanged(nameof(OthersSummary));
        OnPropertyChanged(nameof(MicrophoneSummary));
        NextCommand.NotifyCanExecuteChanged();
        PlayChimeCommand.NotifyCanExecuteChanged();
        TestMicrophoneCommand.NotifyCanExecuteChanged();
    }

    private (string? Problem, string? Note) CheckOthers()
    {
        if (!IsForOthers || !Others.HasDevice)
        {
            return (null, null);
        }

        if (DevicePick.IsSame(Others.ToSetting()?.DeviceId, Me.ToSetting()?.DeviceId))
        {
            return ($"You chose {Others.Name} for yourself in step 1, and it cannot be both. Choose a virtual cable here, or go back and choose your headphones.", null);
        }

        if (Others.Device is not { } device)
        {
            return (null, $"{Others.Name} is not connected. People hear your sounds once it is back.");
        }

        if (WantsVoice == true && Microphone.Device is { } microphone && KnownCables.IsSameDevice(microphone, device))
        {
            return (
                $"{microphone.Name} belongs to the same device. It would pick up your sounds again and again, as a feedback loop. " +
                "Choose another device here, or go back and choose your real microphone.",
                null);
        }

        return (null, KnownCables.IsCable(device)
            ? null
            : "SoundNation does not know this as a virtual cable. If it is a headset or speakers, people do not hear your sounds: they only play there.");
    }

    private void StopMicrophone()
    {
        _poll?.Dispose();
        _poll = null;
        if (IsTestingMicrophone)
        {
            IsTestingMicrophone = false;
            MicrophoneText = "Your microphone is off again.";
        }

        MicrophonePeak = 0;
        MicrophoneActionText = null;
    }

    private void OnFrame(LiveFrame frame)
    {
        MicrophonePeak = frame.Microphone;
        if (frame.Microphone >= VoicePeak && _services.Audio.GetStatus(EndpointRole.Microphone).State == EndpointState.Running)
        {
            MicrophoneText = "SoundNation hears your microphone. Nobody else does: this is only a test.";
        }
    }

    private void OnStatusChanged(object? sender, EventArgs e)
    {
        PlayDueChime();
        if (IsTestingMicrophone)
        {
            ShowMicrophoneStatus();
        }
    }

    private void ShowMicrophoneStatus()
    {
        var advice = _services.Audio.GetAdvice(EndpointRole.Microphone);
        var isRunning = _services.Audio.GetStatus(EndpointRole.Microphone).State == EndpointState.Running;
        MicrophoneText = isRunning ? "Say something: the bar moves when you speak. Nobody hears you, this is only a test." : advice.Text;

        // The list to choose another one is right above.
        MicrophoneActionText = advice.Action == EndpointAction.ChooseDevice ? null : advice.ActionText;
    }

    private void PlayDueChime()
    {
        var status = _services.Audio.GetStatus(EndpointRole.Me);
        if (!_isChimeDue || !DevicePick.IsSame(status.DeviceId, Me.Device?.Id))
        {
            return;
        }

        if (status.State == EndpointState.Running)
        {
            _isChimeDue = false;
            ChimeText = TestChime.Play(_services)
                ? "Two notes are playing. Did you not hear them? Then turn up the volume, or choose another device."
                : "The test sound could not be played. Try again.";
        }
        else if (status.Problem != EndpointProblem.None)
        {
            _isChimeDue = false;
            ChimeText = _services.Audio.GetAdvice(EndpointRole.Me).Text;
        }
    }

    // Opens what is being tested now and closes everything else.
    private void UpdateTrial()
    {
        if (!_isShown)
        {
            return;
        }

        var isTesting = _isHearing || IsTestingMicrophone || Check.IsRunning;
        _services.Audio.Trial = isTesting || IsRunAgain
            ? new()
            {
                Me = _isHearing ? Me.ToSetting() : null,
                Microphone = IsTestingMicrophone ? Microphone.ToSetting() : null,
                VoiceSource = IsTestingMicrophone ? VoiceSourceChoice.Microphone : VoiceSourceChoice.None,
                Others = Check.IsRunning ? Others.ToSetting() : null,
                BufferMilliseconds = _services.Settings.Current.Audio.BufferMilliseconds,
            }
            : null;
    }
}
