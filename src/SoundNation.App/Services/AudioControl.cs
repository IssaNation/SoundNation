using System.Collections.Immutable;
using Avalonia.Threading;
using SoundNation.App.Diagnostics;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.App.Services;

/// <summary>
/// Runs the engine with the user's audio settings. No other code in the app calls the engine's settings:
/// devices, voice source, levels, mutes, sends and the effects on the voice.
/// </summary>
/// <remarks>
/// <para>Everything here is called on the UI thread, and events are raised on it. Nothing waits for a device.</para>
/// <para><b>The microphone.</b> A mute, and turning the microphone off, reach the engine at once, before the
/// setting is saved and whatever the engine still waits for. Turning it on goes only through a configuration
/// made after the latest wish, so nothing that was on its way can turn it on again. The engine gets the
/// levels and mutes before it starts, and it always starts without a voice.</para>
/// <para><b>"Only for me"</b> (<see cref="IsOnlyForMe"/>) is put on top of everything else each time the engine is told
/// something, so no slider, hotkey, saved setting, configuration or sound can undo it. Others get nothing until it ends:</para>
/// <list type="bullet">
/// <item>By its switch, or because its page or the window is left: what was before comes back, in one step.</item>
/// <item>With any mute or unmute of the microphone, by a button, a hotkey, the tray, the small mixer or "Mute everything": it is muted
/// then, whatever was asked for. Who presses the hotkey wants silence, but it would unmute somebody who was muted before.</item>
/// <item>By itself, when the microphone or the device the user hears stops, changes or is turned off, the output is switched, or a
/// <see cref="Trial"/> begins: the microphone is muted then, also in the settings, since the user did not ask for the end.</item>
/// <item>By quitting: the engine goes on as it is until it stops. Nothing of it is saved, so a crash leaves nothing either.</item>
/// </list>
/// <para>All else leaves it on: levels, sends and effects, a sound that mutes the microphone, another device for others.</para>
/// <para>Before the setup is completed no device is opened, except those of a <see cref="Trial"/>.</para>
/// </remarks>
internal sealed class AudioControl : IDisposable
{
    /// <summary>How long after its last movement a slider is saved.</summary>
    internal static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    // Nothing chosen: every device off and the microphone muted.
    private static readonly AudioSettings Nothing = new();

    private readonly IAudioEngine _engine;
    private readonly SettingsService _settings;
    private readonly DeviceNames _names;
    private readonly Action<string> _log;
    private readonly DispatcherTimer _saveTimer;
    private readonly UiRefresh _statusRefresh;
    private readonly EndpointStatus[] _statuses = new EndpointStatus[3];

    // Sliders moved since the last save. Until then their value counts more than the settings.
    private readonly Dictionary<Slider, double> _moved = [];
    private VoiceEffects? _movedEffects;
    private AudioSettings _current;

    // The same with the microphone muted while SilencedBySound, the sounds while AreSoundsSilenced, and the microphone only for the
    // user while IsOnlyForMe: what the engine was told.
    private AudioSettings _sent;
    private OnlyForMe? _onlyForMe;

    // What kept the microphone silent when a profile made the sounds silent. It goes on doing so until it is over.
    private ImmutableHashSet<long> _stillSilencing = [];

    // Set on the engine's threads when one of the two devices stops. It may run again before the UI thread looks.
    private volatile bool _hasDeviceStopped;

    // What the engine should run with, and what it was last told. They differ while a call waits.
    private AudioEngineConfiguration _wanted = new() { VoiceSource = VoiceSource.None };
    private AudioEngineConfiguration _told = new() { VoiceSource = VoiceSource.None };
    private CancellationTokenSource? _newerWish;
    private bool _started;
    private bool _configuring;
    private bool _disposed;

    public AudioControl(IAudioEngine engine, SettingsService settings, DeviceNames names, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(log);

        _engine = engine;
        _settings = settings;
        _names = names;
        _log = log;
        _current = Follow();
        _sent = _current;
        _engine.SetChannels(_sent);
        _saveTimer = new() { Interval = SaveDelay };
        _saveTimer.Tick += (_, _) => SaveSliders();
        _statusRefresh = new(ReadStatuses);
        ReadStatuses();
        engine.EndpointStatusChanged += OnEndpointStatusChanged;
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>
    /// Raised after a device, level, mute, send or effect that the engine should run with has changed, or <see cref="IsOnlyForMe"/>.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised after a device's status changed; see <see cref="GetStatus"/>.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// Raised after <see cref="IsOnlyForMe"/> ended without the user asking for it. The microphone is muted then.
    /// </summary>
    public event EventHandler? OnlyForMeEnded;

    /// <summary>
    /// Raised after <see cref="Trial"/> ended.
    /// </summary>
    public event EventHandler? TrialEnded;

    /// <summary>
    /// Gets or sets devices and a voice source to use instead of the saved ones, for a setup that lets the
    /// user try them first. The microphone is always muted during a trial, though its meter works.
    /// <see langword="null"/> ends the trial and goes back to the settings, or to no device at all if the
    /// setup was never completed.
    /// </summary>
    public AudioSettings? Trial
    {
        get;
        set
        {
            var hasEnded = field is not null && value is null;
            field = value;
            Apply();
            if (hasEnded)
            {
                TrialEnded?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Gets or sets what plays for others, or is about to, and asks for a silent microphone; see <see cref="SilencedBySound"/>. Each time a sound
    /// is started has a number of its own, which it keeps until it is over.
    /// </summary>
    public ImmutableHashSet<long> SilencingStarts
    {
        get;
        set
        {
            if (!field.SetEquals(value))
            {
                field = value;
                Apply();
            }
        }
    } = [];

    /// <summary>
    /// Gets a value indicating whether a sound that is playing keeps the microphone silent, which it does while others hear the sounds.
    /// Nothing of it is saved, and <see cref="Microphone"/> goes on to say what the user chose.
    /// </summary>
    public bool SilencedBySound { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether the sounds are silent for a while, because the user muted everything at once. Nothing of
    /// it is saved, and <see cref="Sounds"/> goes on to say what the user chose for them.
    /// </summary>
    public bool AreSoundsSilenced
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Apply();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether only the user hears the microphone, to try it. <see cref="Microphone"/> goes on to say what
    /// comes back afterwards.
    /// </summary>
    public bool IsOnlyForMe => _onlyForMe is not null;

    /// <summary>
    /// Gets a value indicating whether <see cref="IsOnlyForMe"/> is possible: the microphone and the device the user hears run.
    /// </summary>
    public bool CanBeOnlyForMe => Trial is null
        && _settings.Current.Setup.Completed
        && IsMicrophoneOn
        && _statuses[(int)EndpointRole.Microphone].State == EndpointState.Running
        && _statuses[(int)EndpointRole.Me].State == EndpointState.Running;

    /// <summary>Gets the effects on the voice as they are now, a slider that is being moved included.</summary>
    public VoiceSettings Voice => _current.Voice;

    /// <summary>Gets the microphone channel as it is now, a slider that is being moved included.</summary>
    public ChannelMix Microphone => _current.MicrophoneMix;

    /// <summary>Gets the sounds channel as it is now, a slider that is being moved included.</summary>
    public ChannelMix Sounds => _current.SoundsMix;

    /// <summary>
    /// Gets a value indicating whether the user turned the microphone on. If not, its device is closed.
    /// </summary>
    public bool IsMicrophoneOn => _settings.Current.Audio.EffectiveVoiceSource != VoiceSourceChoice.None;

    /// <summary>
    /// Gets the status of a device, with the name to show for it. While the setup tries devices, that is Windows' name.
    /// </summary>
    public EndpointStatus GetStatus(EndpointRole role)
    {
        var status = _statuses[(int)role];
        return Trial is null ? status with { DeviceName = _names.Of(status.DeviceId, status.DeviceName) } : status;
    }

    /// <summary>
    /// Gets the status of a device in words.
    /// </summary>
    public EndpointAdvice GetAdvice(EndpointRole role)
    {
        // The engine is not asked to use a microphone that is on but not chosen, so it does not know of it.
        var isUnchosen = role == EndpointRole.Microphone && Trial is null && IsMicrophoneOn && _settings.Current.Audio.Microphone is null;
        var status = isUnchosen ? new() { Role = role, Problem = EndpointProblem.NotSelected } : GetStatus(role);

        // It is closed while the voice changer has no engine or no voice, but the user has not turned it off.
        return status.Problem == EndpointProblem.VoiceSourceNone && Trial is null && IsMicrophoneOn && _current.Changer.IsOn
            ? new(Texts.Device_MicrophoneWaits, Severity.None)
            : EndpointAdvice.For(status);
    }

    /// <summary>
    /// Turns the microphone on or off. Off closes its device; a mute alone keeps it open. Turning it on by
    /// hand counts as having done the setup.
    /// </summary>
    public void SetMicrophoneOn(bool on)
    {
        if (!on)
        {
            LeaveMicrophone(VoiceSource.None);
        }

        SaveAudio(audio => audio with { VoiceSource = on ? VoiceSourceChoice.Microphone : VoiceSourceChoice.None }, completesSetup: on);
    }

    /// <summary>
    /// Mutes or unmutes a channel. For the microphone, this ends <see cref="IsOnlyForMe"/>, and the microphone is muted then in any case.
    /// </summary>
    public void SetMuted(EngineChannel channel, bool muted)
    {
        var endsOnlyForMe = IsOnlyForMe && channel == EngineChannel.Microphone && !_disposed;
        if (endsOnlyForMe)
        {
            _onlyForMe = null;
            muted = true;
        }

        if (muted)
        {
            _engine.SetChannelMuted(channel, true);
        }

        SaveAudio(audio => With(audio, channel, settings => settings with { Muted = muted }));
        if (endsOnlyForMe)
        {
            // Nothing was saved if it was so before.
            Apply();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Begins or ends that only the user hears the microphone. Does nothing when it is not possible; see <see cref="CanBeOnlyForMe"/>.
    /// </summary>
    /// <param name="on">Whether only the user hears it. If not, what was before comes back.</param>
    public void SetOnlyForMe(bool on)
    {
        if (_disposed || on == IsOnlyForMe || (on && !CanBeOnlyForMe))
        {
            return;
        }

        if (_onlyForMe is { } tried && !IsStillOnlyForMe(tried))
        {
            // It has ended by itself, and the news of it is still on its way.
            EndOnlyForMeMuted();
            return;
        }

        _hasDeviceStopped = false;
        _onlyForMe = on ? new(_settings.Current.Audio.Microphone?.DeviceId, _settings.Current.Audio.Me?.DeviceId, OwnLevel: 1) : null;
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Ends <see cref="IsOnlyForMe"/> for another reason than the user's wish, with the microphone muted: the user may be talking to
    /// nobody by now, and must not be heard without knowing it.
    /// </summary>
    public void EndOnlyForMeMuted()
    {
        if (IsOnlyForMe && !_disposed)
        {
            SetMuted(EngineChannel.Microphone, true);
            OnlyForMeEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Moves a slider of the effects on the voice: at once in the engine, and in the settings once the slider rests.
    /// </summary>
    /// <param name="effects">All values, with the new one.</param>
    public void MoveEffects(VoiceEffects effects)
    {
        _movedEffects = effects;
        ApplyMoved();
    }

    /// <summary>
    /// Changes the effects on the voice or their presets, and saves it. A slider that was moved is saved first.
    /// </summary>
    /// <param name="change">Returns the new settings from the given ones. It is called more than once, as for <see cref="SettingsService.UpdateAsync"/>.</param>
    public void ChangeVoice(Func<VoiceSettings, VoiceSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        SaveSliders();
        SaveAudio(audio => audio with { Voice = change(audio.Voice) });
    }

    /// <summary>
    /// Changes the settings of the voice changer, and saves it. When it is turned on, the real voice is not heard any more when this returns.
    /// </summary>
    /// <param name="change">As for <see cref="ChangeVoice"/>.</param>
    /// <param name="mutesRealVoice">Whether the microphone is muted if the changer is off after this and was on before.</param>
    public void ChangeChanger(Func<VoiceChangerSettings, VoiceChangerSettings> change, bool mutesRealVoice = false)
    {
        ArgumentNullException.ThrowIfNull(change);
        SaveAudio(audio =>
        {
            var changed = audio with { Changer = change(audio.Changer) };
            return mutesRealVoice && audio.Changer.IsOn && !changed.Changer.IsOn
                ? With(changed, EngineChannel.Microphone, microphone => microphone with { Muted = true })
                : changed;
        });
    }

    /// <summary>
    /// Changes settings of which those of the audio are only a part, in one save: this is how a profile goes on. A slider that was moved is
    /// saved first, so it counts for what was on until now.
    /// </summary>
    /// <param name="change">As for <see cref="ChangeVoice"/>.</param>
    public void ChangeTogether(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        SaveSliders();

        // A profile that turns the sounds down does not turn the microphone on: that waits until the sound is over.
        _stillSilencing = AreSoundsHeard ? SilencingStarts : _stillSilencing;

        // Who was not heard, because the microphone is not connected, may not know that another one would be. The engine knows it best, but
        // during a trial it uses another one.
        var isHeard = Trial is null
            && _engine.GetEndpointStatus(EndpointRole.Microphone) is { State: EndpointState.Running or EndpointState.Opening, Problem: EndpointProblem.None } status
            && string.Equals(status.DeviceId, _settings.Current.Audio.Microphone?.DeviceId, StringComparison.OrdinalIgnoreCase);
        Save(settings => isHeard ? change(settings) : ProfileSwitch.MuteIfAnother(settings, change(settings)));
        FindSilence();
    }

    /// <summary>
    /// Sets a channel's level: at once in the engine, and in the settings once the slider rests.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="level">The linear level. 1 is unity.</param>
    public void SetLevel(EngineChannel channel, double level) => Move(new(channel, AudioOutputs.None), level);

    /// <summary>
    /// Sets how much of a channel goes to an output, as <see cref="SetLevel"/> does for its level.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="output">One output.</param>
    /// <param name="level">The linear level. 1 is unity.</param>
    public void SetSend(EngineChannel channel, AudioOutputs output, double level)
    {
        if (output is not (AudioOutputs.Me or AudioOutputs.Others))
        {
            throw new ArgumentOutOfRangeException(nameof(output), output, "Must be one output.");
        }

        Move(new(channel, output), level);
    }

    /// <summary>
    /// Chooses a device, or none. Choosing no microphone closes the one in use at once. Choosing a device by
    /// hand counts as having done the setup.
    /// </summary>
    public void SelectDevice(EndpointRole role, AudioDeviceInfo? device)
    {
        var choice = device is null ? null : new AudioDeviceChoice { DeviceId = device.Id, Name = device.Name };
        SaveAudio(audio => With(audio, role, choice), completesSetup: device is not null);
    }

    /// <summary>
    /// Chooses the device the user hears for SoundNation alone: it stays when Windows' output changes.
    /// </summary>
    /// <param name="device">The device, or <see langword="null"/> for none.</param>
    public void SelectOwnHearing(AudioDeviceInfo? device) => SaveAudio(
        audio => With(audio, EndpointRole.Me, device is null ? null : new() { DeviceId = device.Id, Name = device.Name }) with { MeFollowsOutput = false },
        completesSetup: device is not null);

    /// <summary>
    /// Chooses the device the user hears, as <see cref="SelectDevice"/> does, and ends that they hear their own microphone: on speakers it
    /// would howl. One save has both, so that it cannot come back there after a crash.
    /// </summary>
    public void SelectHearingWithoutMicrophone(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        // Before the device changes. A slider that still moves counts no more.
        _engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Me, 0);
        _moved.Remove(new(EngineChannel.Microphone, AudioOutputs.Me));
        SaveAudio(
            audio => With(With(audio, EndpointRole.Me, new() { DeviceId = device.Id, Name = device.Name }), EngineChannel.Microphone, microphone => microphone with { Me = 0 }),
            completesSetup: true);
    }

    /// <summary>
    /// Allows the chosen microphone together with the device others hear, although it looks as if it records
    /// what others hear. Ask the user first. It holds for exactly this pair.
    /// </summary>
    public void AllowFeedbackPair() => SaveAudio(audio => audio with
    {
        AllowedFeedbackPair = new() { MicrophoneDeviceId = audio.Microphone?.DeviceId, OthersDeviceId = audio.Others?.DeviceId },
    });

    /// <summary>
    /// Tries a device that does not run again now.
    /// </summary>
    public void Retry(EndpointRole role) => _engine.RetryEndpoint(role);

    /// <summary>
    /// Changes one device in audio settings, for a <see cref="Trial"/>.
    /// </summary>
    public static AudioSettings With(AudioSettings audio, EndpointRole role, AudioDeviceChoice? choice) => role switch
    {
        EndpointRole.Me => audio with { Me = choice },
        EndpointRole.Others => audio with { Others = choice },
        EndpointRole.Microphone => audio with { Microphone = choice },
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown device."),
    };

    /// <summary>
    /// Starts the engine if the setup is completed. Without that it starts with the first <see cref="Trial"/>
    /// or once the setup is completed.
    /// </summary>
    public void Start() => Apply();

    /// <summary>
    /// Saves the sliders that were moved. Happens by itself after <see cref="SaveDelay"/>; quitting does it at once.
    /// </summary>
    public void SaveSliders()
    {
        _saveTimer.Stop();
        if (_moved.Count == 0 && _movedEffects is null)
        {
            return;
        }

        // Only these fields, so that a mute made in the meantime is not written back.
        var (moved, effects) = (_moved.ToArray(), _movedEffects);
        _moved.Clear();
        _movedEffects = null;
        SaveAudio(audio => With(moved.Aggregate(audio, With), effects));
    }

    /// <summary>
    /// Saves the sliders and lets go of the engine. The engine goes on; whoever made it stops it.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SaveSliders();
        _disposed = true;
        _statusRefresh.Dispose();
        _engine.EndpointStatusChanged -= OnEndpointStatusChanged;
        _settings.Changed -= OnSettingsChanged;
    }

    private static AudioSettings With(AudioSettings audio, EngineChannel channel, Func<ChannelSettings, ChannelSettings> change) => audio with
    {
        Channels = channel == EngineChannel.Microphone
            ? audio.Channels with { Microphone = change(audio.Channels.Microphone) }
            : audio.Channels with { Sounds = change(audio.Channels.Sounds) },
    };

    private static AudioSettings With(AudioSettings audio, KeyValuePair<Slider, double> moved) =>
        With(audio, moved.Key.Channel, settings => moved.Key.Output switch
        {
            AudioOutputs.Me => settings with { Me = moved.Value },
            AudioOutputs.Others => settings with { Others = moved.Value },
            _ => settings with { Level = moved.Value },
        });

    private static AudioSettings With(AudioSettings audio, VoiceEffects? effects) =>
        effects is { } values ? audio with { Voice = audio.Voice with { Effects = audio.Voice.Effects.With(values) } } : audio;

    private void OnSettingsChanged(object? sender, EventArgs e) => Apply();

    private void OnEndpointStatusChanged(object? sender, EndpointStatus status)
    {
        if (status is { Role: EndpointRole.Microphone or EndpointRole.Me, State: not EndpointState.Running })
        {
            _hasDeviceStopped = true;
        }

        _statusRefresh.Request();
    }

    private void SaveAudio(Func<AudioSettings, AudioSettings> change, bool completesSetup = false) => Save(settings => settings with
    {
        Audio = change(settings.Audio),
        Setup = completesSetup ? settings.Setup with { Completed = true } : settings.Setup,
    });

    private void Save(Func<AppSettings, AppSettings> change)
    {
        // A change that ends "Only for me" mutes the microphone in the same save: with two, a crash in between would leave it live.
        var tried = _onlyForMe;
        _settings.Save(settings => change(settings) is var changed && tried?.IsStillChosen(changed.Audio) == false
            ? changed with { Audio = With(changed.Audio, EngineChannel.Microphone, microphone => microphone with { Muted = true }) }
            : changed);
    }

    private void Move(Slider slider, double level)
    {
        if (double.IsNaN(level))
        {
            return;
        }

        _moved[slider] = Math.Clamp(level, 0, ChannelSettings.MaxLevel);
        ApplyMoved();
    }

    private void ApplyMoved()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
        Apply();
    }

    // What the engine should run with: the settings, or a trial, and the sliders on top.
    private AudioSettings Follow()
    {
        var saved = _settings.Current;
        if (Trial is null && !saved.Setup.Completed)
        {
            return With(Nothing with { Voice = saved.Audio.Voice }, _movedEffects);
        }

        var audio = saved.Audio;
        if (Trial is { } trial)
        {
            audio = With(trial with { Channels = audio.Channels, Voice = audio.Voice }, EngineChannel.Microphone, microphone => microphone with { Muted = true });
        }

        return With(_moved.Aggregate(audio, With), _movedEffects);
    }

    // Known before the engine is told of the sounds, so that not a moment of the microphone is heard with them.
    private void FindSilence()
    {
        _stillSilencing = AreSoundsHeard ? [] : _stillSilencing.Intersect(SilencingStarts);
        SilencedBySound = !(AreSoundsHeard ? SilencingStarts : _stillSilencing).IsEmpty;
    }

    private bool AreSoundsHeard => _current.SoundsMix is { Muted: false, Level: > 0, Others: > 0 };

    // Whether what the user tries is still what they began to try. The statuses come later than the settings.
    private bool IsStillOnlyForMe(OnlyForMe tried) => CanBeOnlyForMe && !_hasDeviceStopped && tried.IsStillChosen(_settings.Current.Audio);

    private void Apply()
    {
        if (_disposed)
        {
            return;
        }

        if (_onlyForMe is { } tried && !IsStillOnlyForMe(tried))
        {
            EndOnlyForMeMuted();
        }

        var before = _sent;
        var (followed, wasSilenced) = (_current, SilencedBySound);
        _current = Follow();
        FindSilence();
        _sent = SilencedBySound ? With(_current, EngineChannel.Microphone, microphone => microphone with { Muted = true }) : _current;
        _sent = AreSoundsSilenced ? With(_sent, EngineChannel.Sounds, sounds => sounds with { Muted = true }) : _sent;
        if (_onlyForMe is not null)
        {
            // Last, so that nothing undoes it. A send that goes to 0 meanwhile keeps its last level: 1 in its place would be a shock.
            var own = _current.MicrophoneMix.Me is > 0 and var level ? level : _onlyForMe.OwnLevel;
            _onlyForMe = _onlyForMe with { OwnLevel = own };
            _sent = With(_sent, EngineChannel.Microphone, microphone => microphone with { Muted = false, Me = own, Others = 0 });
        }

        var configuration = _current.ToEngineConfiguration();
        if (configuration.Microphone.IsNone)
        {
            configuration = configuration with { VoiceSource = VoiceSource.None };
        }

        if (configuration.VoiceSource == VoiceSource.Microphone && _current.Changer.IsOn)
        {
            // Also if there is no changed voice yet, or none any more: then others hear nothing, and not the real one.
            configuration = configuration with { VoiceSource = VoiceSource.External };
        }

        // Silence first, then the devices, and what makes the microphone heard last.
        if (_sent.MicrophoneMix.Muted)
        {
            _engine.SetChannelMuted(EngineChannel.Microphone, true);
        }

        if (configuration.VoiceSource != VoiceSource.Microphone)
        {
            LeaveMicrophone(configuration.VoiceSource);
        }

        _wanted = configuration;
        Configure();
        SetChannel(EngineChannel.Sounds, before.SoundsMix, _sent.SoundsMix);
        SetChannel(EngineChannel.Microphone, before.MicrophoneMix, _sent.MicrophoneMix);
        if (_sent.Voice.ActiveEffects is var effects && effects != before.Voice.ActiveEffects)
        {
            _engine.SetVoiceEffects(effects);
        }

        if (_current != followed || SilencedBySound != wasSilenced)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetChannel(EngineChannel channel, ChannelMix before, ChannelMix now)
    {
        if (now != before)
        {
            _engine.SetChannel(channel, now);
        }
    }

    // Ends that the real voice is heard. The engine lets this win over every configuration it was given before, also over one that still waits.
    private void LeaveMicrophone(VoiceSource source)
    {
        _wanted = _wanted with { VoiceSource = source };
        if (_told.VoiceSource == source || (_told.VoiceSource == VoiceSource.None && source == VoiceSource.External))
        {
            // Nothing is heard now, and a microphone is opened with the configuration that names it.
            return;
        }

        try
        {
            _engine.SetVoiceSource(source);
            _told = _told with { VoiceSource = source };
        }
        catch (InvalidOperationException)
        {
            // The engine has stopped, so no microphone is open. The configuration follows all the same.
        }
    }

    private void Configure()
    {
        if (_wanted == _told && _started)
        {
            return;
        }

        if (!_started && Trial is null && !_settings.Current.Setup.Completed)
        {
            return;
        }

        // Only the waiting ends; the engine takes the changes in the order it was told.
        _newerWish?.Cancel();
        if (!_configuring)
        {
            _ = ConfigureAsync();
        }
    }

    // Tells the engine the latest wish, one at a time, until there is no newer one.
    private async Task ConfigureAsync()
    {
        _configuring = true;
        try
        {
            while (!_disposed && (!_started || _wanted != _told))
            {
                using var newerWish = new CancellationTokenSource();
                _newerWish = newerWish;
                Task settled;
                if (_started)
                {
                    _told = _wanted;
                    settled = _engine.ConfigureAsync(_told, CancellationToken.None);
                }
                else
                {
                    // A new engine's microphone is not muted, so this comes first. The voice follows with the
                    // next configuration, which is made right after this one.
                    _started = true;
                    _engine.SetChannels(_sent);
                    _told = _wanted with { VoiceSource = VoiceSource.None };
                    settled = _engine.StartAsync(_told, CancellationToken.None);
                }

                // A driver that hangs must not delay the next wish.
                if (_wanted != _told && _engine.IsRunning)
                {
                    LogFailure(settled);
                    continue;
                }

                try
                {
                    // Until the engine runs, it could not be told to turn a voice off again, so it is told of none.
                    await settled.WaitAsync(_engine.IsRunning ? newerWish.Token : CancellationToken.None);
                }
                catch (OperationCanceledException) when (newerWish.IsCancellationRequested)
                {
                    LogFailure(settled);
                }
                finally
                {
                    _newerWish = null;
                }
            }
        }
        catch (Exception exception)
        {
            // No device problem ends here; those are statuses. The next change tries again.
            _log($"The audio engine did not take its configuration: {AppLog.Describe(exception)}.");
            _started = _engine.IsRunning;
        }
        finally
        {
            _newerWish = null;
            _configuring = false;
        }
    }

    private void LogFailure(Task task) => task.ContinueWith(
        failed => _log($"The audio engine did not take its configuration: {AppLog.Describe(failed.Exception!.InnerException!)}."),
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    private void ReadStatuses()
    {
        var changed = false;
        for (var role = EndpointRole.Me; role <= EndpointRole.Microphone; role++)
        {
            var status = _engine.GetEndpointStatus(role);
            changed |= status != _statuses[(int)role];
            _statuses[(int)role] = status;
        }

        if (_onlyForMe is { } tried && !IsStillOnlyForMe(tried))
        {
            EndOnlyForMeMuted();
        }

        if (changed)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A value that a slider moves: a channel's level, or its send to an output.</summary>
    private readonly record struct Slider(EngineChannel Channel, AudioOutputs Output);

    /// <summary>With which devices the user tries the microphone, and how loud they hear it.</summary>
    private sealed record OnlyForMe(string? MicrophoneId, string? MeId, double OwnLevel)
    {
        public bool IsStillChosen(AudioSettings audio) => audio.EffectiveVoiceSource != VoiceSourceChoice.None
            && audio.Microphone?.DeviceId == MicrophoneId
            && audio.Me?.DeviceId == MeId;
    }
}
