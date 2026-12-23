using System.Runtime.CompilerServices;
using SoundNation.Audio.Endpoints;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceInput;
using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Audio.Wasapi;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.Audio;

/// <summary>
/// The audio engine on WASAPI shared mode through NAudio: two outputs, each on its own device clock,
/// audio thread and limiter, with the voice passed through drift-corrected queues.
/// </summary>
/// <remarks>
/// It opens exactly the devices named in its <see cref="AudioEngineConfiguration"/> and never falls back
/// to another one, never changes a device's volume, and never changes Windows' default devices.
/// The real-time rules its audio threads follow are in the project README.
/// </remarks>
public sealed class AudioEngine : IAudioEngine, IEndpointHost
{
    /// <summary>The highest accepted linear gain, level or send: 16, which is +24 dB.</summary>
    public const float MaxGain = 16f;

    private static readonly TimeSpan MinFade = TimeSpan.FromMilliseconds(1);
    private static readonly TimeSpan MaxFade = TimeSpan.FromSeconds(2);

    // A voice queue reserves room for a stall this long beyond its target before audio is dropped.
    private static readonly TimeSpan QueueHeadroom = TimeSpan.FromMilliseconds(250);

    // The capture buffer only bounds how much can pile up while the thread is stalled; event mode still
    // delivers every device period, so a long one adds no delay.
    private static readonly TimeSpan MinCaptureBuffer = TimeSpan.FromMilliseconds(100);

    // The most sound assumed to be on its way through a microphone and its driver before it reaches that
    // buffer. Wireless headsets are the slowest.
    private static readonly TimeSpan CaptureDelay = TimeSpan.FromMilliseconds(250);

    private readonly IEndpointSystem _system;
    private readonly TimeProvider _time;
    private readonly Func<INoiseSuppressor> _createSuppressor;
    private readonly VoiceRouting _routing = new();
    private readonly MixerParameters _parameters;
    private readonly ExternalVoiceHost _externalVoice;
    private readonly EndpointController _meController;
    private readonly EndpointController _othersController;
    private readonly EndpointController _microphoneController;
    private readonly EventPump _events;

    // Starting, stopping, configuring and disposing take turns. A start holds it only until it has told
    // the controllers what to open, so that a stop need not wait for a device that hangs.
    private readonly SemaphoreSlim _transition = new(1, 1);

    // Guards everything below. It is held only for moments, never during a driver call, and the audio
    // threads never take it; to them the control side is a single writer.
    private readonly Lock _gate = new();
    private readonly VoiceRegistry _voices = new();
    private readonly long?[] _openedAt = new long?[3];
    private AudioEngineConfiguration _configuration = new();
    private IExternalVoiceTransport? _transport;
    private long _run;
    private long _voiceSourceCalls;
    private bool _running;
    private bool _disposed;

    // Goes up whenever a capture thread had to be given up; see ExternalVoiceLink.Epoch.
    private int _captureEpoch;

    // The streams in use, the microphone that feeds the voice bus, and the one that each output's voice queue
    // comes from.
    private OutputStream? _me;
    private OutputStream? _others;
    private MicrophoneStream? _microphone;
    private MicrophoneStream? _voice;
    private MicrophoneStream? _meVoice;
    private MicrophoneStream? _othersVoice;

    // The counters of closed streams and queues. After a reset, less what the open ones had counted.
    private OutputStatistics _meTotals;
    private OutputStatistics _othersTotals;
    private MicrophoneStatistics _microphoneTotals;
    private VoiceBusStatistics _voiceBusTotals;

    /// <summary>Creates an engine. It opens no device until <see cref="StartAsync"/>.</summary>
    public AudioEngine()
        : this(new WasapiEndpointSystem(), TimeProvider.System)
    {
    }

    /// <summary>Creates an engine on other devices and another clock, and perhaps with other noise suppression, for tests.</summary>
    internal AudioEngine(IEndpointSystem system, TimeProvider time, Func<INoiseSuppressor>? createSuppressor = null)
    {
        _createSuppressor = createSuppressor ?? (() => new RnNoise());
        _system = system;
        _time = time;
        _parameters = new MixerParameters(_routing.Session, time);
        _externalVoice = new ExternalVoiceHost(_routing, time);
        _meController = new EndpointController(EndpointRole.Me, system, this, time);
        _othersController = new EndpointController(EndpointRole.Others, system, this, time);
        _microphoneController = new EndpointController(EndpointRole.Microphone, system, this, time);
        _events = new EventPump(
            CollectEvents,
            status => EndpointStatusChanged?.Invoke(this, status),
            engineEvent => EventRaised?.Invoke(this, engineEvent),
            time);
        system.DeviceChanged += OnDeviceChanged;
    }

    /// <inheritdoc/>
    public event EventHandler<EndpointStatus>? EndpointStatusChanged;

    /// <inheritdoc/>
    public event EventHandler<EngineEvent>? EventRaised;

    /// <inheritdoc/>
    public bool IsRunning => Volatile.Read(ref _running);

    /// <inheritdoc/>
    public long GlitchCount => GetStatistics().GlitchCount;

    /// <inheritdoc/>
    public AudioEngineMeters Meters { get; } = new();

    /// <inheritdoc/>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_gate)
            {
                return _voices.Count;
            }
        }
    }

    /// <summary>Gets a value indicating whether every device and event has been dealt with for now, for tests.</summary>
    internal bool IsIdle => _meController.IsIdle && _othersController.IsIdle && _microphoneController.IsIdle
        && _externalVoice.IsIdle && _events.IsIdle;

    private IExternalVoiceTransport? WantedTransport =>
        _running && _configuration.VoiceSource == VoiceSource.External ? _transport : null;

    /// <inheritdoc/>
    public async Task StartAsync(AudioEngineConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        await _transition.WaitAsync(cancellationToken).ConfigureAwait(false);
        long run;
        Task settled;
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
                if (_running)
                {
                    throw new InvalidOperationException("The audio engine is already running.");
                }

                run = ++_run;
                _meTotals = default;
                _othersTotals = default;
                _microphoneTotals = default;
                _voiceBusTotals = default;
                Volatile.Write(ref _running, true);
                settled = Task.WhenAll(Apply(configuration));
            }
        }
        finally
        {
            _transition.Release();
        }

        try
        {
            await settled.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await StopCoreAsync(run).ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken = default) =>
        // Stopping always runs to the end, so that no device is left open and the meters are cleared;
        // the token only stops the caller waiting for it.
        StopCoreAsync().WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public async Task ConfigureAsync(AudioEngineConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        long calls;
        lock (_gate)
        {
            calls = _voiceSourceCalls;
        }

        // A voice source that was set while this waited for its turn is the newer wish.
        var settled = await ChangeAsync(
            () => Task.WhenAll(Apply(calls == _voiceSourceCalls ? configuration : configuration with { VoiceSource = _configuration.VoiceSource })),
            cancellationToken).ConfigureAwait(false);
        await settled.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<EndpointStatus> SelectEndpointAsync(EndpointRole role, EndpointSelection selection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        _ = ControllerOf(role);
        var settled = await ChangeAsync(
            () => Apply(_configuration.With(role, selection), retry: role)[(int)role],
            cancellationToken).ConfigureAwait(false);
        return await settled.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void RetryEndpoint(EndpointRole role) => ControllerOf(role).Retry();

    /// <inheritdoc/>
    public EndpointStatus GetEndpointStatus(EndpointRole role) => ControllerOf(role).Status;

    /// <inheritdoc/>
    public void SetVoiceSource(VoiceSource source)
    {
        if (!Enum.IsDefined(source))
        {
            throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown voice source.");
        }

        lock (_gate)
        {
            ThrowIfStopped();
            _voiceSourceCalls++;
            Apply(_configuration with { VoiceSource = source });
        }
    }

    /// <inheritdoc/>
    public void SetExternalVoiceTransport(IExternalVoiceTransport? transport)
    {
        lock (_gate)
        {
            _transport = transport;
            if (_running)
            {
                Apply(_configuration);
            }
        }
    }

    /// <inheritdoc/>
    public void ResetVoiceBus() => _routing.Session.Begin(AudioClock.Now(_time));

    /// <inheritdoc/>
    public PlayResult PlaySound(SoundClip clip, PlayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        options ??= PlayOptions.Default;
        options.Validate();
        if (clip.FrameCount == 0)
        {
            return new PlayResult(VoiceId.None, AudioOutputs.None, PlayRefusal.EmptyClip);
        }

        PlayResult result;
        lock (_gate)
        {
            if (!_running)
            {
                return new PlayResult(VoiceId.None, AudioOutputs.None, PlayRefusal.EngineStopped);
            }

            // Sounds that ended a moment ago hold their places until they are collected.
            CollectVoices();
            result = _voices.Play(
                clip,
                options.WithoutBoost ? CancelBoost(options) : options,
                _me is { IsPlaying: true } me ? me.Mixer : null,
                _others is { IsPlaying: true } others ? others.Mixer : null);
        }

        _events.Wake();
        return result;
    }

    private PlayOptions CancelBoost(PlayOptions options)
    {
        return options with { MeSend = Cancel(options.MeSend, AudioOutputs.Me), OthersSend = Cancel(options.OthersSend, AudioOutputs.Others) };

        float Cancel(float send, AudioOutputs output) =>
            send / Math.Max(1f, _parameters.GetEffectiveGain(EngineChannel.Sounds, output));
    }

    /// <inheritdoc/>
    public void StopSound(VoiceId voice, TimeSpan? fadeOut = null)
    {
        var frames = ToFadeFrames(fadeOut);
        lock (_gate)
        {
            _voices.Stop(voice, frames);
        }
    }

    /// <inheritdoc/>
    public void StopAllSounds(TimeSpan? fadeOut = null)
    {
        var frames = ToFadeFrames(fadeOut);
        lock (_gate)
        {
            _voices.StopAll(frames);
        }
    }

    /// <inheritdoc/>
    public void PauseSound(VoiceId voice)
    {
        lock (_gate)
        {
            _voices.Pause(voice);
        }
    }

    /// <inheritdoc/>
    public void ResumeSound(VoiceId voice)
    {
        lock (_gate)
        {
            _voices.Resume(voice);
        }
    }

    /// <inheritdoc/>
    public void RestartSound(VoiceId voice)
    {
        lock (_gate)
        {
            _voices.Restart(voice);
        }
    }

    /// <inheritdoc/>
    public void SetSoundGain(VoiceId voice, float gain)
    {
        ValidateGain(gain);
        lock (_gate)
        {
            _voices.SetGain(voice, gain);
        }
    }

    /// <inheritdoc/>
    public int GetVoices(Span<VoiceInfo> destination)
    {
        lock (_gate)
        {
            return _voices.GetVoices(destination);
        }
    }

    /// <inheritdoc/>
    public void SetChannelLevel(EngineChannel channel, float level)
    {
        ValidateChannel(channel);
        ValidateGain(level);
        lock (_gate)
        {
            _parameters.SetLevel(channel, level);
        }
    }

    /// <inheritdoc/>
    public void SetChannelMuted(EngineChannel channel, bool muted)
    {
        ValidateChannel(channel);
        lock (_gate)
        {
            _parameters.SetMuted(channel, muted);
        }
    }

    /// <inheritdoc/>
    public void SetSendLevel(EngineChannel channel, AudioOutputs outputs, float level)
    {
        ValidateChannel(channel);
        ValidateOutputs(outputs);
        ValidateGain(level);
        lock (_gate)
        {
            _parameters.SetSend(channel, outputs, level);
        }
    }

    /// <inheritdoc/>
    public void SetChannel(EngineChannel channel, ChannelMix mix)
    {
        ValidateChannel(channel);
        ValidateGain(mix.Level);
        ValidateGain(mix.Me);
        ValidateGain(mix.Others);
        lock (_gate)
        {
            _parameters.SetMix(channel, mix);
        }
    }

    /// <inheritdoc/>
    public void SetVoiceEffects(VoiceEffects effects)
    {
        ValidateRange(effects.Gain, VoiceEffects.MinGain, VoiceEffects.MaxGain);
        ValidateRange(effects.NoiseSuppressionStrength, 0, 1);
        if (effects.Gate)
        {
            // While the gate is off there need not be one: the default has none.
            ValidateRange(effects.GateThreshold, VoiceEffects.MinGateThreshold, VoiceEffects.MaxGateThreshold);
        }

        ValidateRange(effects.Bass, -VoiceEffects.MaxTone, VoiceEffects.MaxTone);
        ValidateRange(effects.Warmth, -VoiceEffects.MaxTone, VoiceEffects.MaxTone);
        ValidateRange(effects.Mids, -VoiceEffects.MaxTone, VoiceEffects.MaxTone);
        ValidateRange(effects.Clarity, -VoiceEffects.MaxTone, VoiceEffects.MaxTone);
        ValidateRange(effects.Brightness, -VoiceEffects.MaxTone, VoiceEffects.MaxTone);
        ValidateRange(effects.CompressorAmount, 0, 1);
        if (effects.NoiseSuppression)
        {
            // Not under the lock: it may read from the disk.
            RnNoise.Prepare();
        }

        lock (_gate)
        {
            var current = _routing.Effects;
            if (current.Effects == effects)
            {
                return;
            }

            // The values before the session: see VoiceSession.
            var next = new VoiceChainValues(effects);
            _routing.Effects = next;
            if (next.Way != current.Way)
            {
                ResetVoiceBus();
            }
        }
    }

    /// <inheritdoc/>
    public AudioEngineStatistics GetStatistics()
    {
        lock (_gate)
        {
            var open = ReadOpenStreams();
            return open with
            {
                Me = open.Me.Add(_meTotals),
                Others = open.Others.Add(_othersTotals),
                Microphone = open.Microphone.Add(_microphoneTotals),
                VoiceBus = open.VoiceBus.Add(_voiceBusTotals),
            };
        }
    }

    /// <inheritdoc/>
    public void ResetMinMaxStatistics()
    {
        lock (_gate)
        {
            _me?.ResetWindows();
            _others?.ResetWindows();
            _microphone?.ResetWindows();
        }
    }

    /// <inheritdoc/>
    public void ResetStatistics()
    {
        lock (_gate)
        {
            // The counters belong to the audio threads, so they are not set back; what they have counted
            // so far is taken off from now on.
            var open = ReadOpenStreams();
            _meTotals = default(OutputStatistics).Add(open.Me, -1);
            _othersTotals = default(OutputStatistics).Add(open.Others, -1);
            _microphoneTotals = default(MicrophoneStatistics).Add(open.Microphone, -1);
            _voiceBusTotals = default(VoiceBusStatistics).Add(open.VoiceBus, -1);
        }

        ResetMinMaxStatistics();
    }

    /// <summary>
    /// Stops the engine for good and closes the devices.
    /// </summary>
    /// <returns>A task that completes when the devices are closed.</returns>
    public async ValueTask DisposeAsync()
    {
        // From here on nothing new starts.
        Volatile.Write(ref _disposed, true);
        await StopCoreAsync().ConfigureAwait(false);
        _system.DeviceChanged -= OnDeviceChanged;
        EndpointController[] controllers = [_meController, _othersController, _microphoneController];
        foreach (var controller in controllers)
        {
            controller.End();
        }

        await Task.WhenAll(controllers.Select(controller => controller.Completion)).ConfigureAwait(false);
        await TimeLimit.RunAsync(_system.Dispose, EndpointController.CallLimit, _time).ConfigureAwait(false);
        _events.Complete();
    }

    /// <inheritdoc/>
    IEndpointStream IEndpointHost.Open(
        EndpointRole role, EndpointDescription description, EndpointTarget target, Func<bool> isWanted, Action<Exception?> onStopped)
    {
        ThrowIfUnwanted(isWanted);
        var deviceId = description.Device.Id;
        if (role == EndpointRole.Microphone)
        {
            int epoch;
            lock (_gate)
            {
                epoch = _captureEpoch;
            }

            var effects = new VoiceChain(_createSuppressor(), Meters.Gate);
            var bus = new VoiceBus(_routing, _parameters, Meters.Voice, _time, epoch, target.Buffer, CaptureDelay, effects);
            var microphone = new MicrophoneStream(
                description, _system.OpenCapture(deviceId, target.Buffer), bus, Meters.Microphone, onStopped, _time);
            return Start(microphone, microphone.Start, isWanted);
        }

        var output = OutputOf(role);
        var mixer = new OutputMixer(output, _parameters, Meters.For(output), _time, RenderMonitor.WarmUpCallbacks);
        var stream = new OutputStream(description, _system.OpenRender(deviceId, target.Buffer), mixer, onStopped, _time);
        return Start(stream, stream.Start, isWanted);
    }

    /// <inheritdoc/>
    void IEndpointHost.OnFeedbackChecked()
    {
        lock (_gate)
        {
            ConnectVoice();
        }
    }

    /// <inheritdoc/>
    void IEndpointHost.Publish(EndpointRole role, IEndpointStream stream)
    {
        lock (_gate)
        {
            _openedAt[(int)role] = _time.GetTimestamp();
            if (role == EndpointRole.Microphone)
            {
                _microphone = (MicrophoneStream)stream;
                ConnectVoice();
            }
            else
            {
                if (role == EndpointRole.Others)
                {
                    // It may have come back as something else, or Windows can describe it only now. So it gets
                    // no voice before a check that began after it opened.
                    _microphoneController.CheckPair(forget: true);
                }

                StreamOf(role) = (OutputStream)stream;
                ConnectVoice();
            }
        }

        _events.Wake();
    }

    /// <inheritdoc/>
    void IEndpointHost.Retire(EndpointRole role, IEndpointStream stream)
    {
        lock (_gate)
        {
            if (stream is MicrophoneStream microphone)
            {
                DrainVoiceBusEvents();
                _microphone = null;
                ConnectVoice();
                _microphoneTotals = _microphoneTotals.Add(microphone.GetStatistics() with { Endpoint = TakeRunningTime(role) });
                _voiceBusTotals = _voiceBusTotals.Add(microphone.VoiceBus.GetStatistics());
            }
            else
            {
                var output = (OutputStream)stream;
                _voices.Detach(output.Mixer);
                output.Mixer.SetMicrophone(null);
                StreamOf(role) = null;
                ConnectVoice();
                TotalsOf(role) = TotalsOf(role).Add(output.GetStatistics() with { Endpoint = TakeRunningTime(role) });
            }
        }

        _events.Wake();
    }

    /// <inheritdoc/>
    void IEndpointHost.Closed(EndpointRole role, IEndpointStream stream, bool abandoned)
    {
        if (role != EndpointRole.Microphone)
        {
            Meters.For(OutputOf(role)).Clear();
            return;
        }

        Meters.Microphone.Clear();
        Meters.Voice.Clear();
        Meters.Gate.Clear();
        lock (_gate)
        {
            if (abandoned)
            {
                // The old capture thread may be stuck while it hands over a block, and can go on at any time. A
                // new link that is not for it keeps it out.
                _captureEpoch++;
                _ = _externalVoice.SwitchAsync(WantedTransport, _captureEpoch);
            }
        }
    }

    /// <inheritdoc/>
    void IEndpointHost.OnStatusChanged(in EndpointStatus status, EndpointChange change)
    {
        var counted = new EndpointStatistics
        {
            Opens = change == EndpointChange.Opened ? 1 : 0,
            Losses = change == EndpointChange.Lost ? 1 : 0,
            OpenFailures = change == EndpointChange.OpenFailed ? 1 : 0,
        };
        lock (_gate)
        {
            if (status.Role == EndpointRole.Microphone)
            {
                _microphoneTotals = _microphoneTotals.Add(new MicrophoneStatistics { Endpoint = counted });
            }
            else
            {
                TotalsOf(status.Role) = TotalsOf(status.Role).Add(new OutputStatistics { Endpoint = counted });
            }
        }

        _events.Post(status);
    }

    internal static void ValidateGain(float gain, [CallerArgumentExpression(nameof(gain))] string? name = null)
    {
        if (!(gain is >= 0f and <= MaxGain))
        {
            throw new ArgumentOutOfRangeException(name, gain, $"Must be between 0 and {MaxGain}.");
        }
    }

    private static void ValidateRange(double value, double min, double max, [CallerArgumentExpression(nameof(value))] string? name = null)
    {
        if (!(value >= min && value <= max))
        {
            throw new ArgumentOutOfRangeException(name, value, $"Must be between {min} and {max}.");
        }
    }

    private static IEndpointStream Start(IEndpointStream stream, Action start, Func<bool> isWanted)
    {
        try
        {
            // Opening can take seconds. A microphone that was turned off meanwhile must not start to record.
            ThrowIfUnwanted(isWanted);
            start();
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static void ThrowIfUnwanted(Func<bool> isWanted)
    {
        if (!isWanted())
        {
            throw new OperationCanceledException();
        }
    }

    // Makes a change under both locks, and hands back the task that completes when the devices have settled.
    private async Task<Task<T>> ChangeAsync<T>(Func<Task<T>> change, CancellationToken cancellationToken)
    {
        await _transition.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                ThrowIfStopped();
                return change();
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task StopCoreAsync(long? run = null)
    {
        await _transition.WaitAsync().ConfigureAwait(false);
        try
        {
            Task closed;
            lock (_gate)
            {
                if (!_running || (run ?? _run) != _run)
                {
                    return;
                }

                Volatile.Write(ref _running, false);
                _voices.StopForEngine();

                // Closing joins the audio threads, which the controllers do on the pool.
                closed = Task.WhenAll(
                    _meController.ApplyAsync(EndpointTarget.Off),
                    _othersController.ApplyAsync(EndpointTarget.Off),
                    _microphoneController.ApplyAsync(EndpointTarget.Off),
                    _externalVoice.SwitchAsync(null, _captureEpoch));

                // The voice stops now, also when a driver keeps a controller from closing the microphone.
                ConnectVoice();
            }

            await closed.ConfigureAwait(false);
            Meters.Clear();
            _events.Wake();
        }
        finally
        {
            _transition.Release();
        }
    }

    // Takes over a configuration. A device for which nothing changed is left alone: it may be one that hangs.
    // Returns the tasks that complete when each device has settled, by role. Under _gate.
    private Task<EndpointStatus>[] Apply(AudioEngineConfiguration configuration, EndpointRole? retry = null)
    {
        _configuration = configuration;
        if (_routing.Source != configuration.VoiceSource)
        {
            _routing.Source = configuration.VoiceSource;
            ResetVoiceBus();
        }

        _ = _externalVoice.SwitchAsync(WantedTransport, _captureEpoch);

        var settled = new Task<EndpointStatus>[_openedAt.Length];
        for (var role = EndpointRole.Me; role <= EndpointRole.Microphone; role++)
        {
            settled[(int)role] = ControllerOf(role).ApplyAsync(TargetOf(role), retry == role);
        }

        // Devices that are no longer wanted, or not allowed together, must not carry the voice from now on,
        // however long it takes to close them.
        ConnectVoice();

        // The voice bus has nobody to wake the pump, which polls it only while an external source is used.
        _events.Wake();
        return settled;
    }

    private EndpointTarget TargetOf(EndpointRole role)
    {
        var configuration = _configuration;
        var selection = configuration.For(role);
        if (role != EndpointRole.Microphone)
        {
            return new EndpointTarget(selection, EndpointProblem.NotSelected, configuration.BufferDuration)
            {
                Refusal = role == EndpointRole.Me && configuration.IsMeSameAsOthers ? EndpointProblem.SameAsOthers : EndpointProblem.None,
            };
        }

        // A muted microphone stays open, so that an unmute is instant. Only a source that does not use it
        // closes it.
        var used = configuration.VoiceSource == VoiceSource.Microphone || WantedTransport is not null;
        var buffer = TimeSpan.FromTicks(Math.Max(MinCaptureBuffer.Ticks, configuration.BufferDuration.Ticks * 2));
        return new EndpointTarget(
            used ? selection : EndpointSelection.None,
            selection.IsNone ? EndpointProblem.NotSelected : EndpointProblem.VoiceSourceNone,
            buffer)
        {
            Queue = configuration.MicrophoneQueueDuration,
            OthersId = configuration.Others.DeviceId,
            AllowedPair = configuration.AllowMicrophoneFromOthersDevice,
        };
    }

    // Lets the open microphone feed the voice bus, if it is the one that is wanted now, and gives each open
    // output its own queue from it, or none. What the controllers still have to close must not carry the
    // voice meanwhile, so all of this goes by the configuration as it is now. Every pair of streams gets a new
    // queue, so a stream that was given up can never write into, or read from, one that is in use. Others get
    // one only from a microphone that was checked, and me none on the others device. Under _gate.
    private void ConnectVoice()
    {
        var wanted = _running ? TargetOf(EndpointRole.Microphone).Device.DeviceId : null;
        var voice = _microphone is not null && EndpointTarget.IsSameDevice(_microphone.Description.Device.Id, wanted) ? _microphone : null;
        var changed = voice != _voice;
        if (changed)
        {
            _voice?.Detach();
            _voice = voice;
            ResetVoiceBus();
            Meters.Microphone.Clear();
            Meters.Voice.Clear();
            Meters.Gate.Clear();
        }

        var mayFeedMe = _me is not null && !_configuration.IsMeSameAsOthers
            && EndpointTarget.IsSameDevice(_me.Description.Device.Id, _configuration.Me.DeviceId);
        var mayFeedOthers = voice is not null && _others is not null
            && _microphoneController.MayFeed(voice.Description.Device.Id, _others.Description.Device.Id);
        ConnectVoice(EndpointRole.Me, mayFeedMe ? voice : null, ref _meVoice);
        ConnectVoice(EndpointRole.Others, mayFeedOthers ? voice : null, ref _othersVoice);
        if (changed)
        {
            voice?.Attach();
        }
    }

    private void ConnectVoice(EndpointRole role, MicrophoneStream? wanted, ref MicrophoneStream? source)
    {
        var output = StreamOf(role);
        if (output is null)
        {
            wanted = null;
        }

        if (wanted == source)
        {
            return;
        }

        source?.VoiceBus.SetTarget((int)role, null);
        source = wanted;
        if (output is null)
        {
            // It is closing, and its queue's counters go into the totals with the rest of it.
            return;
        }

        TotalsOf(role) = TotalsOf(role).Add(new OutputStatistics { MicrophoneQueue = OutputStream.Describe(output.VoiceQueue) });
        if (wanted is null)
        {
            output.SetVoiceQueue(null);
            return;
        }

        var targetFrames = AudioEngineFormat.ToFrames(_configuration.MicrophoneQueueDuration);
        var ring = new AudioRingBuffer(targetFrames + AudioEngineFormat.ToFrames(QueueHeadroom) + OutputMixer.MaxBlockFrames);
        output.SetVoiceQueue(new DriftCorrector(ring, targetFrames, OutputMixer.MaxBlockFrames, session: _routing.Session));
        if (role == EndpointRole.Others)
        {
            // Others hear nothing said before they were connected, though a voice changer may still be at it.
            ResetVoiceBus();
        }

        wanted.VoiceBus.SetTarget((int)role, ring);
    }

    // On Windows' own thread, which must not be held up. Nothing that holds _gate waits for Windows.
    private void OnDeviceChanged(string deviceId)
    {
        _meController.OnDeviceChanged(deviceId);
        _othersController.OnDeviceChanged(deviceId);
        _microphoneController.OnDeviceChanged(deviceId);
        lock (_gate)
        {
            // If it is the microphone or the others output, they are checked again before others hear the voice.
            ConnectVoice();
        }
    }

    // What the open streams have counted, and the state of everything. Under _gate.
    private AudioEngineStatistics ReadOpenStreams()
    {
        var bus = _microphone?.VoiceBus.GetStatistics() ?? new VoiceBusStatistics { LatencyMilliseconds = double.NaN };
        var health = _externalVoice.Health;
        return new AudioEngineStatistics
        {
            IsRunning = _running,
            Me = (_me?.GetStatistics() ?? OutputStatistics.Closed) with { Endpoint = ReadEndpoint(EndpointRole.Me) },
            Others = (_others?.GetStatistics() ?? OutputStatistics.Closed) with { Endpoint = ReadEndpoint(EndpointRole.Others) },
            Microphone = (_microphone?.GetStatistics() ?? MicrophoneStatistics.Closed) with { Endpoint = ReadEndpoint(EndpointRole.Microphone) },
            VoiceBus = bus with
            {
                Source = _configuration.VoiceSource,
                State = ReadVoiceBusState(bus.State),
                Session = (uint)_routing.Session.Id,
                Health = health?.Health ?? default,
                HealthDetail = health?.Detail,
            },
        };
    }

    private VoiceBusState ReadVoiceBusState(VoiceBusState external) => _configuration.VoiceSource switch
    {
        _ when !_running => VoiceBusState.Off,
        VoiceSource.None => VoiceBusState.Off,
        VoiceSource.External when _routing.Link is null => VoiceBusState.ExternalMissing,
        _ when _voice is null => VoiceBusState.NoMicrophone,
        VoiceSource.Microphone => VoiceBusState.Microphone,
        _ => external,
    };

    private EndpointStatistics ReadEndpoint(EndpointRole role) => new()
    {
        Status = ControllerOf(role).Status,
        RunningTime = _openedAt[(int)role] is { } openedAt ? _time.GetElapsedTime(openedAt) : TimeSpan.Zero,
    };

    private EndpointStatistics TakeRunningTime(EndpointRole role)
    {
        var endpoint = ReadEndpoint(role);
        _openedAt[(int)role] = null;
        return endpoint;
    }

    // Runs on the event pump. Returns whether more may come without anybody saying so.
    private bool CollectEvents()
    {
        lock (_gate)
        {
            CollectVoices();
            DrainVoiceBusEvents();
            return _voices.Count > 0 || (_microphone is not null && WantedTransport is not null);
        }
    }

    private void CollectVoices() => _voices.Collect((voice, tag, reason) =>
        _events.Post(new EngineEvent(EngineEventKind.VoiceEnded, voice, tag, reason)));

    private void DrainVoiceBusEvents()
    {
        while (_microphone is not null && _microphone.VoiceBus.Events.TryDequeue(out var kind))
        {
            _events.Post(new EngineEvent(kind));
        }
    }

    private void ThrowIfStopped()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        if (!_running)
        {
            throw new InvalidOperationException("The audio engine is not running.");
        }
    }

    private EndpointController ControllerOf(EndpointRole role) => role switch
    {
        EndpointRole.Me => _meController,
        EndpointRole.Others => _othersController,
        EndpointRole.Microphone => _microphoneController,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown endpoint."),
    };

    private ref OutputStream? StreamOf(EndpointRole role)
    {
        if (role == EndpointRole.Me)
        {
            return ref _me;
        }

        return ref _others;
    }

    private ref OutputStatistics TotalsOf(EndpointRole role)
    {
        if (role == EndpointRole.Me)
        {
            return ref _meTotals;
        }

        return ref _othersTotals;
    }

    private static AudioOutputs OutputOf(EndpointRole role) => role == EndpointRole.Me ? AudioOutputs.Me : AudioOutputs.Others;

    private static int ToFadeFrames(TimeSpan? fadeOut)
    {
        if (fadeOut is not { } fade)
        {
            return VoicePool.FadeOutFrames;
        }

        if (fade < MinFade || fade > MaxFade)
        {
            throw new ArgumentOutOfRangeException(nameof(fadeOut), fade, "Must be between 1 millisecond and 2 seconds.");
        }

        return AudioEngineFormat.ToFrames(fade);
    }

    private static void ValidateOutputs(AudioOutputs outputs)
    {
        if ((outputs & ~AudioOutputs.Both) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outputs), outputs, "Unknown output.");
        }
    }

    private static void ValidateChannel(EngineChannel channel)
    {
        if (channel is not (EngineChannel.Microphone or EngineChannel.Sounds))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unknown channel.");
        }
    }
}
