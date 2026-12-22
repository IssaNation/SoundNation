using Avalonia.Threading;
using SoundNation.App.Diagnostics;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Settings;

namespace SoundNation.App.Services;

/// <summary>
/// Runs the engine with the user's audio settings. No other code in the app calls the engine's settings:
/// devices, voice source, levels, mutes and sends.
/// </summary>
/// <remarks>
/// <para>Everything here is called on the UI thread, and events are raised on it. Nothing waits for a device.</para>
/// <para><b>The microphone.</b> A mute, and turning the microphone off, reach the engine at once, before the
/// setting is saved and whatever the engine still waits for. Turning it on goes only through a configuration
/// made after the latest wish, so nothing that was on its way can turn it on again. The engine gets the
/// levels and mutes before it starts, and it always starts without a voice.</para>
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
    private AudioSettings _current;

    // The same with the microphone muted while SilencedBySound, and the sounds while AreSoundsSilenced: what the engine was told.
    private AudioSettings _sent;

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
    /// Raised after a device, level, mute or send that the engine should run with has changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised after a device's status changed; see <see cref="GetStatus"/>.
    /// </summary>
    public event EventHandler? StatusChanged;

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
            field = value;
            Apply();
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether a sound that is playing keeps the microphone silent. Nothing of
    /// it is saved, and <see cref="Microphone"/> goes on to say what the user chose.
    /// </summary>
    public bool SilencedBySound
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
        return EndpointAdvice.For(isUnchosen ? new() { Role = role, Problem = EndpointProblem.NotSelected } : GetStatus(role));
    }

    /// <summary>
    /// Turns the microphone on or off. Off closes its device; a mute alone keeps it open. Turning it on by
    /// hand counts as having done the setup.
    /// </summary>
    public void SetMicrophoneOn(bool on)
    {
        if (!on)
        {
            TurnVoiceOff();
        }

        SaveAudio(audio => audio with { VoiceSource = on ? VoiceSourceChoice.Microphone : VoiceSourceChoice.None }, completesSetup: on);
    }

    /// <summary>
    /// Mutes or unmutes a channel.
    /// </summary>
    public void SetMuted(EngineChannel channel, bool muted)
    {
        if (muted)
        {
            _engine.SetChannelMuted(channel, true);
        }

        SaveAudio(audio => With(audio, channel, settings => settings with { Muted = muted }));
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
        if (_moved.Count == 0)
        {
            return;
        }

        // Only these fields, so that a mute made in the meantime is not written back.
        var moved = _moved.ToArray();
        _moved.Clear();
        SaveAudio(audio => moved.Aggregate(audio, With));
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

    private void OnSettingsChanged(object? sender, EventArgs e) => Apply();

    private void OnEndpointStatusChanged(object? sender, EndpointStatus status) => _statusRefresh.Request();

    private void SaveAudio(Func<AudioSettings, AudioSettings> change, bool completesSetup = false) =>
        _settings.Save(settings => settings with
        {
            Audio = change(settings.Audio),
            Setup = completesSetup ? settings.Setup with { Completed = true } : settings.Setup,
        });

    private void Move(Slider slider, double level)
    {
        if (double.IsNaN(level))
        {
            return;
        }

        _moved[slider] = Math.Clamp(level, 0, ChannelSettings.MaxLevel);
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
            return Nothing;
        }

        var audio = saved.Audio;
        if (Trial is { } trial)
        {
            audio = With(trial with { Channels = audio.Channels }, EngineChannel.Microphone, microphone => microphone with { Muted = true });
        }

        return _moved.Aggregate(audio, With);
    }

    private void Apply()
    {
        if (_disposed)
        {
            return;
        }

        var before = _sent;
        var followed = _current;
        _current = Follow();
        _sent = SilencedBySound ? With(_current, EngineChannel.Microphone, microphone => microphone with { Muted = true }) : _current;
        _sent = AreSoundsSilenced ? With(_sent, EngineChannel.Sounds, sounds => sounds with { Muted = true }) : _sent;
        var configuration = _current.ToEngineConfiguration();
        if (configuration.Microphone.IsNone)
        {
            configuration = configuration with { VoiceSource = VoiceSource.None };
        }

        // Silence first, then the devices, and what makes the microphone heard last.
        if (_sent.MicrophoneMix.Muted)
        {
            _engine.SetChannelMuted(EngineChannel.Microphone, true);
        }

        if (configuration.VoiceSource == VoiceSource.None)
        {
            TurnVoiceOff();
        }

        _wanted = configuration;
        Configure();
        SetChannel(EngineChannel.Microphone, before.MicrophoneMix, _sent.MicrophoneMix);
        SetChannel(EngineChannel.Sounds, before.SoundsMix, _sent.SoundsMix);
        if (_current != followed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetChannel(EngineChannel channel, ChannelMix before, ChannelMix now)
    {
        if (now.Level != before.Level)
        {
            _engine.SetChannelLevel(channel, now.Level);
        }

        if (now.Me != before.Me)
        {
            _engine.SetSendLevel(channel, AudioOutputs.Me, now.Me);
        }

        if (now.Others != before.Others)
        {
            _engine.SetSendLevel(channel, AudioOutputs.Others, now.Others);
        }

        if (now.Muted != before.Muted)
        {
            _engine.SetChannelMuted(channel, now.Muted);
        }
    }

    // The engine lets this win over every configuration it was given before, also over one that still waits.
    private void TurnVoiceOff()
    {
        _wanted = _wanted with { VoiceSource = VoiceSource.None };
        if (_told.VoiceSource == VoiceSource.None)
        {
            return;
        }

        try
        {
            _engine.SetVoiceSource(VoiceSource.None);
            _told = _told with { VoiceSource = VoiceSource.None };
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

        if (changed)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A value that a slider moves: a channel's level, or its send to an output.</summary>
    private readonly record struct Slider(EngineChannel Channel, AudioOutputs Output);
}
