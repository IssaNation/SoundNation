using SoundNation.Audio;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.App.Tests;

/// <summary>
/// An engine without devices or audio. It keeps the rules of the real one that the app relies on: a new one is
/// not muted, a configuration can take long, and a later <see cref="SetVoiceSource"/> wins over one that waits.
/// </summary>
/// <remarks>
/// It writes down each call, and also whether the microphone was ever open or could ever be heard. Every device
/// that is chosen runs, unless <see cref="Problems"/> says otherwise.
/// </remarks>
internal sealed class FakeAudioEngine : IAudioEngine
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly List<VoiceInfo> _voices = [];
    private readonly Dictionary<EndpointRole, EndpointStatus> _statuses = new()
    {
        [EndpointRole.Me] = new() { Role = EndpointRole.Me },
        [EndpointRole.Others] = new() { Role = EndpointRole.Others },
        [EndpointRole.Microphone] = new() { Role = EndpointRole.Microphone },
    };

    private long _lastVoice;
    private int _voiceSourceCalls;

    public event EventHandler<EndpointStatus>? EndpointStatusChanged;

    public event EventHandler<EngineEvent>? EventRaised;

    /// <summary>Gets the calls so far, such as "Start None" or "Mute Microphone".</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Gets how each sound that was started plays.</summary>
    public List<PlayOptions> Played { get; } = [];

    /// <summary>Gets each sound that was started.</summary>
    public List<SoundClip> PlayedClips { get; } = [];

    /// <summary>Gets the configuration in use.</summary>
    public AudioEngineConfiguration? Configuration { get; private set; }

    /// <summary>Gets what changes the voice, if anything does.</summary>
    public IExternalVoiceTransport? Transport { get; private set; }

    /// <summary>Gets a value indicating whether the microphone's device is open now and its real voice is used.</summary>
    public bool IsMicrophoneOpen => IsRunning && Configuration is { VoiceSource: VoiceSource.Microphone, Microphone.IsNone: false };

    /// <summary>Gets a value indicating whether others can hear the microphone now.</summary>
    public bool IsMicrophoneHeard => IsMicrophoneOpen && Channels[EngineChannel.Microphone] is { Muted: false, Level: > 0, Others: > 0 };

    /// <summary>Gets a value indicating whether the user hears their microphone now.</summary>
    public bool IsMicrophoneHeardByUser => IsMicrophoneOpen && Channels[EngineChannel.Microphone] is { Muted: false, Level: > 0, Me: > 0 };

    /// <summary>Gets a value indicating whether the microphone's device was open at any time.</summary>
    public bool WasMicrophoneOpened { get; private set; }

    /// <summary>Gets a value indicating whether others could hear the microphone at any time.</summary>
    public bool WasMicrophoneHeard { get; private set; }

    /// <summary>Gets the channels. A new engine has everything at unity and nothing muted.</summary>
    public Dictionary<EngineChannel, FakeChannel> Channels { get; } = new()
    {
        [EngineChannel.Microphone] = new(),
        [EngineChannel.Sounds] = new(),
    };

    /// <summary>Gets the effects on the voice.</summary>
    public VoiceEffects VoiceEffects { get; private set; }

    /// <summary>Gets the problems that devices have when they are to be opened.</summary>
    public Dictionary<EndpointRole, EndpointProblem> Problems { get; } = [];

    /// <summary>Gets or sets what <see cref="StartAsync"/> waits for before its task ends.</summary>
    public TaskCompletionSource? HoldStart { get; set; }

    /// <summary>Gets or sets what each <see cref="ConfigureAsync"/> waits for before it does anything.</summary>
    public TaskCompletionSource? HoldConfigure { get; set; }

    /// <summary>Gets or sets what <see cref="DisposeAsync"/> waits for.</summary>
    public TaskCompletionSource? HoldDispose { get; set; }

    /// <summary>Gets or sets what the next start or configuration throws.</summary>
    public Exception? FailWith { get; set; }

    public bool IsRunning { get; private set; }

    public bool IsDisposed { get; private set; }

    public long GlitchCount { get; set; }

    public AudioEngineMeters Meters { get; } = new();

    public int ActiveVoiceCount => _voices.Count;

    /// <summary>Gets how often the voices were read, which is once for each frame of the poll.</summary>
    public int GetVoicesCalls { get; private set; }

    public async Task StartAsync(AudioEngineConfiguration configuration, CancellationToken cancellationToken = default)
    {
        Record($"Start {configuration.VoiceSource}");
        ThrowIfFailing();
        if (IsRunning)
        {
            throw new InvalidOperationException("The engine is already running.");
        }

        IsRunning = true;
        Use(configuration);
        if (HoldStart is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        Record("Stop");
        IsRunning = false;
        return Task.CompletedTask;
    }

    public async Task ConfigureAsync(AudioEngineConfiguration configuration, CancellationToken cancellationToken = default)
    {
        Record($"Configure {configuration.VoiceSource}");
        ThrowIfFailing();
        ThrowIfStopped();
        var voiceSourceCalls = _voiceSourceCalls;
        if (HoldConfigure is { } hold)
        {
            // The change is made all the same when nobody waits for it any more.
            await ApplyAfterAsync(hold.Task).WaitAsync(cancellationToken);
            return;
        }

        Use(configuration);

        async Task ApplyAfterAsync(Task before)
        {
            await before;
            Use(voiceSourceCalls == _voiceSourceCalls ? configuration : configuration with { VoiceSource = Configuration!.VoiceSource });
        }
    }

    public async Task<EndpointStatus> SelectEndpointAsync(EndpointRole role, EndpointSelection selection, CancellationToken cancellationToken = default)
    {
        await ConfigureAsync(Configuration!.With(role, selection), cancellationToken);
        return GetEndpointStatus(role);
    }

    public void RetryEndpoint(EndpointRole role) => Record($"Retry {role}");

    public EndpointStatus GetEndpointStatus(EndpointRole role)
    {
        lock (_gate)
        {
            return _statuses[role];
        }
    }

    public void SetVoiceSource(VoiceSource source)
    {
        Record($"Voice {source}");
        ThrowIfStopped();
        _voiceSourceCalls++;
        Use(Configuration! with { VoiceSource = source });
    }

    public void SetExternalVoiceTransport(IExternalVoiceTransport? transport)
    {
        Transport = transport;
        if (IsRunning)
        {
            Use(Configuration!);
        }
    }

    public void ResetVoiceBus()
    {
    }

    /// <summary>Gets or sets what happens once a voice plays, before whoever started it knows.</summary>
    public Action? AfterPlay { get; set; }

    public PlayResult PlaySound(SoundClip clip, PlayOptions? options = null)
    {
        options ??= PlayOptions.Default;
        Record("Play");
        if (!IsRunning)
        {
            return new(default, AudioOutputs.None, PlayRefusal.EngineStopped);
        }

        var playingOn = (options.MeSend > 0 && IsRunningOn(EndpointRole.Me) ? AudioOutputs.Me : AudioOutputs.None)
            | (options.OthersSend > 0 && IsRunningOn(EndpointRole.Others) ? AudioOutputs.Others : AudioOutputs.None);
        if (playingOn == AudioOutputs.None)
        {
            return new(default, AudioOutputs.None, PlayRefusal.NoOutput);
        }

        Played.Add(options);
        PlayedClips.Add(clip);
        var voice = new VoiceId(++_lastVoice);
        var length = options.Trim?.FitTo(clip.Duration.TotalSeconds) is { } part ? TimeSpan.FromSeconds(part.End!.Value - part.Start) : clip.Duration;
        _voices.Add(new(voice, options.Tag, VoicePlayState.Playing, playingOn, TimeSpan.Zero, length));
        AfterPlay?.Invoke();
        return new(voice, playingOn, PlayRefusal.None);
    }

    public void StopSound(VoiceId voice, TimeSpan? fadeOut = null)
    {
        Record("StopSound");
        End(voice);
    }

    public void StopAllSounds(TimeSpan? fadeOut = null)
    {
        Record("StopAll");
        foreach (var voice in _voices.ToList())
        {
            End(voice.Voice);
        }
    }

    public void PauseSound(VoiceId voice) => SetState(voice, VoicePlayState.Paused);

    public void ResumeSound(VoiceId voice) => SetState(voice, VoicePlayState.Playing);

    public void RestartSound(VoiceId voice) => Move(voice, TimeSpan.Zero);

    public void SetSoundGain(VoiceId voice, float gain)
    {
    }

    public int GetVoices(Span<VoiceInfo> destination)
    {
        GetVoicesCalls++;
        _voices.CopyTo(destination);
        return _voices.Count;
    }

    public void SetChannelLevel(EngineChannel channel, float level)
    {
        ChangeLevel(channel, level);
        Watch();
    }

    public void SetChannelMuted(EngineChannel channel, bool muted)
    {
        ChangeMuted(channel, muted);
        Watch();
    }

    public void SetSendLevel(EngineChannel channel, AudioOutputs outputs, float level)
    {
        ChangeSend(channel, outputs, level);
        Watch();
    }

    // Written down as the single calls would be, so that a test does not depend on which of them the app uses. All of it is heard at once.
    public void SetChannel(EngineChannel channel, ChannelMix mix)
    {
        var now = Channels[channel];
        if (mix.Muted && !now.Muted)
        {
            ChangeMuted(channel, true);
        }

        if (mix.Level != now.Level)
        {
            ChangeLevel(channel, mix.Level);
        }

        if (mix.Me != now.Me)
        {
            ChangeSend(channel, AudioOutputs.Me, mix.Me);
        }

        if (mix.Others != now.Others)
        {
            ChangeSend(channel, AudioOutputs.Others, mix.Others);
        }

        if (!mix.Muted && now.Muted)
        {
            ChangeMuted(channel, false);
        }

        Watch();
    }

    public void SetVoiceEffects(VoiceEffects effects)
    {
        Record("Effects");
        VoiceEffects = effects;
    }

    public AudioEngineStatistics GetStatistics() => new() { IsRunning = IsRunning, VoiceBus = new() { State = VoiceBusState } };

    /// <summary>Gets or sets what the voice does, for the statistics.</summary>
    public VoiceBusState VoiceBusState { get; set; }

    /// <summary>Tells what has happened, as the engine does from a thread of its own.</summary>
    public void Raise(EngineEventKind kind) => EventRaised?.Invoke(this, new(kind));

    public void ResetMinMaxStatistics()
    {
    }

    public void ResetStatistics()
    {
    }

    public async ValueTask DisposeAsync()
    {
        Record("Dispose");
        if (HoldDispose is { } hold)
        {
            await hold.Task;
        }

        IsRunning = false;
        IsDisposed = true;
    }

    /// <summary>Begins anew to watch whether others can hear the microphone; see <see cref="WasMicrophoneHeard"/>.</summary>
    public void WatchMicrophone()
    {
        WasMicrophoneHeard = false;
        Watch();
    }

    /// <summary>Changes the state of a device, as when it is unplugged.</summary>
    public void SetStatus(EndpointStatus status)
    {
        lock (_gate)
        {
            if (_statuses[status.Role] == status)
            {
                return;
            }

            _statuses[status.Role] = status;
        }

        EndpointStatusChanged?.Invoke(this, status);
    }

    /// <summary>Ends a sound, as when it has been played to its end.</summary>
    public void End(VoiceId voice)
    {
        var index = _voices.FindIndex(info => info.Voice == voice);
        if (index >= 0)
        {
            var tag = _voices[index].Tag;
            _voices.RemoveAt(index);
            EventRaised?.Invoke(this, new(EngineEventKind.VoiceEnded, voice, tag));
        }
    }

    /// <summary>Moves a sound to a position.</summary>
    public void Move(VoiceId voice, TimeSpan position) => Change(voice, info => info with { Position = position });

    private void SetState(VoiceId voice, VoicePlayState state) => Change(voice, info => info with { State = state });

    private void Change(VoiceId voice, Func<VoiceInfo, VoiceInfo> change)
    {
        var index = _voices.FindIndex(info => info.Voice == voice);
        if (index >= 0)
        {
            _voices[index] = change(_voices[index]);
        }
    }

    private bool IsRunningOn(EndpointRole role) => GetEndpointStatus(role).State == EndpointState.Running;

    private void Use(AudioEngineConfiguration configuration)
    {
        Configuration = configuration;
        Watch();
        for (var role = EndpointRole.Me; role <= EndpointRole.Microphone; role++)
        {
            var selection = configuration.For(role);
            var problem = selection.IsNone ? EndpointProblem.NotSelected
                : role == EndpointRole.Microphone && configuration.VoiceSource != VoiceSource.Microphone && (configuration.VoiceSource == VoiceSource.None || Transport is null) ? EndpointProblem.VoiceSourceNone
                : Problems.GetValueOrDefault(role);
            SetStatus(new()
            {
                Role = role,
                Problem = problem,
                State = problem switch
                {
                    EndpointProblem.None => EndpointState.Running,
                    EndpointProblem.NotSelected or EndpointProblem.VoiceSourceNone => EndpointState.Off,
                    _ => EndpointState.Waiting,
                },
                DeviceId = selection.DeviceId,
                DeviceName = selection.LastKnownName,
            });
        }
    }

    private void ChangeLevel(EngineChannel channel, float level)
    {
        Record($"Level {channel} {level:0.##}");
        Channels[channel].Level = level;
    }

    private void ChangeMuted(EngineChannel channel, bool muted)
    {
        Record($"{(muted ? "Mute" : "Unmute")} {channel}");
        Channels[channel].Muted = muted;
    }

    private void ChangeSend(EngineChannel channel, AudioOutputs outputs, float level)
    {
        Record($"Send {channel} {outputs} {level:0.##}");
        if (outputs.HasFlag(AudioOutputs.Me))
        {
            Channels[channel].Me = level;
        }

        if (outputs.HasFlag(AudioOutputs.Others))
        {
            Channels[channel].Others = level;
        }
    }

    private void Watch()
    {
        WasMicrophoneOpened |= IsMicrophoneOpen;
        WasMicrophoneHeard |= IsMicrophoneHeard;
    }

    private void Record(string call)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }
    }

    private void ThrowIfStopped()
    {
        if (!IsRunning)
        {
            throw new InvalidOperationException("The engine is not running.");
        }
    }

    private void ThrowIfFailing()
    {
        if (FailWith is { } failure)
        {
            FailWith = null;
            throw failure;
        }
    }

    /// <summary>One channel's settings.</summary>
    internal sealed class FakeChannel
    {
        public float Level { get; set; } = 1;

        public bool Muted { get; set; }

        public float Me { get; set; } = 1;

        public float Others { get; set; } = 1;
    }
}
