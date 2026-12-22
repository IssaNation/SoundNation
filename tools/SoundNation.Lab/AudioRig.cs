using NAudio.CoreAudioApi;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// The devices and helpers that <c>audio-check</c> and <c>audio-soak</c> share: the engine on the
/// named devices, the optional tone feed for a virtual microphone, the recordings that check what
/// reached each output, and the guard that keeps test tones away from anyone recording.
/// </summary>
internal sealed class AudioRig : IAsyncDisposable
{
    public const int MicrophoneToneHz = 440;
    public const double TestToneDbfs = -30;

    /// <summary>
    /// How long after the start the recordings begin to be checked. Starting a stream on a virtual
    /// cable can glitch at its far end once; that is start-up, which the engine's own counters
    /// cover, not the steady state the checks are about.
    /// </summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);

    public static readonly string[] ValueOptions =
        ["--me", "--others", "--mic", "--mic-feed", "--mic-feed-dbfs", "--others-capture", "--guard", "--buffer-ms", "--mic-queue-ms"];
    public static readonly string[] RepeatableOptions = ["--guard"];

    /// <summary>The switches both commands take.</summary>
    public static readonly string[] FlagOptions = ["--unguarded"];

    private readonly MMDeviceEnumerator _enumerator;
    private readonly List<MMDevice> _devices;

    // Started in StartAsync; stopped in reverse order.
    private readonly List<IDisposable> _running = [];
    private readonly CancellationTokenSource _tripped = new();

    // The guard's thread and StartAsync both touch the tone feed: whichever comes second stops it.
    private readonly Lock _tripGate = new();
    private ToneFeeder? _feeder;
    private bool _hasTripped;
    private string? _guardReason;

    private AudioRig(MMDeviceEnumerator enumerator, List<MMDevice> devices)
    {
        _enumerator = enumerator;
        _devices = devices;
    }

    public required MMDevice MeDevice { get; init; }

    public required MMDevice OthersDevice { get; init; }

    public MMDevice? MicrophoneDevice { get; init; }

    public MMDevice? MicrophoneFeedDevice { get; init; }

    /// <summary>Gets the level of the tone fed to the microphone, in dBFS: at most the test level.</summary>
    public double MicrophoneFeedDbfs { get; init; } = TestToneDbfs;

    /// <summary>
    /// Gets the recording device that receives the others output, such as the far end of a virtual
    /// cable, to check it end to end; without it the others output is checked by loopback.
    /// </summary>
    public MMDevice? OthersCaptureDevice { get; init; }

    public required AudioEngineConfiguration Configuration { get; init; }

    /// <summary>Gets the recording endpoints that must stay free of other programs while the test runs, and why each is guarded.</summary>
    public required IReadOnlyList<(string Id, string Name, string Reason)> GuardedDevices { get; init; }

    /// <summary>Gets a value indicating whether --unguarded allows a run with nothing guarded.</summary>
    public bool Unguarded { get; init; }

    /// <summary>
    /// Gets a value indicating whether a microphone without a --mic-feed tone is passed through live
    /// (--pass-mic). Otherwise it is muted in the mix before the engine starts.
    /// </summary>
    public bool PassMicrophone { get; init; }

    /// <summary>Gets a value indicating whether the microphone is muted in the mix for the whole run.</summary>
    public bool MicrophoneMuted => MicrophoneDevice is not null && MicrophoneFeedDevice is null && !PassMicrophone;

    public AudioEngine Engine { get; } = new();

    /// <summary>
    /// Gets the recording end of the others device, or <see langword="null"/> if it has none. The engine must
    /// refuse it as the microphone.
    /// </summary>
    public EndpointSelection? OthersFarEnd { get; init; }

    /// <summary>Gets the log of the engine's devices, once started.</summary>
    public EndpointLog? Endpoints { get; private set; }

    public SignalMonitor? MeMonitor { get; private set; }

    /// <summary>
    /// Gets a second recording of the fed microphone, straight from the device, or <see langword="null"/>.
    /// A glitch there comes from the feed or the virtual device, not from the engine.
    /// </summary>
    public SignalMonitor? MicrophoneMonitor { get; private set; }

    /// <summary>Gets the recording of the others output, or <see langword="null"/> when it is the same device as me.</summary>
    public SignalMonitor? OthersMonitor { get; private set; }

    /// <summary>
    /// Gets a second recording of the others output, by loopback of the device the engine plays to, or
    /// <see langword="null"/>. A glitch that is in only one of the two recordings is the cable's, not the engine's.
    /// </summary>
    public SignalMonitor? OthersSentMonitor { get; private set; }

    /// <summary>
    /// Gets the gain of the microphone endpoint itself (its volume in Windows, read only), in dB.
    /// A fed tone arrives at the feed level plus this.
    /// </summary>
    public double MicrophoneGainDb => MicrophoneDevice?.AudioEndpointVolume.MasterVolumeLevel ?? 0;

    /// <summary>Gets the level the fed microphone tone should arrive at, in dBFS.</summary>
    public double ExpectedMicrophoneDbfs => MicrophoneFeedDbfs + MicrophoneGainDb;

    /// <summary>Gets a value indicating whether both outputs are recorded together, as one signal.</summary>
    public bool OutputsRecordedTogether => OthersMonitor is null;

    /// <summary>
    /// Gets a value indicating whether the me recording holds only, and all of, the Lab's own sound:
    /// both outputs and the tone feed (process loopback).
    /// </summary>
    public bool MeRecordsOwnSound { get; private set; }

    public bool OutputsShareDevice => string.Equals(MeDevice.ID, OthersDevice.ID, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a token that is cancelled when the guard sees another program start recording.</summary>
    public CancellationToken GuardTripped => _tripped.Token;

    /// <summary>Gets why the guard stopped the test, or <see langword="null"/>.</summary>
    public string? GuardReason => Volatile.Read(ref _guardReason);

    /// <summary>Resolves the devices on the command line. Opens no stream.</summary>
    public static AudioRig Create(LabArguments arguments)
    {
        var enumerator = new MMDeviceEnumerator();
        var devices = new List<MMDevice>();
        try
        {
            var me = Keep(devices, LabDevices.Find(enumerator, arguments.GetRequired("--me"), DataFlow.Render));
            var others = Keep(devices, LabDevices.Find(enumerator, arguments.GetRequired("--others"), DataFlow.Render));
            var micName = arguments.GetValue("--mic") ?? "none";
            var mic = micName.Equals("none", StringComparison.OrdinalIgnoreCase)
                ? null
                : Keep(devices, LabDevices.Find(enumerator, micName, DataFlow.Capture));
            var feed = arguments.GetValue("--mic-feed") is { } feedName
                ? Keep(devices, LabDevices.Find(enumerator, feedName, DataFlow.Render))
                : null;
            var othersCapture = arguments.GetValue("--others-capture") is { } othersCaptureName
                ? Keep(devices, LabDevices.Find(enumerator, othersCaptureName, DataFlow.Capture))
                : null;
            if (feed is not null && mic is null)
            {
                throw new LabUsageException("--mic-feed plays a tone for the microphone, so it needs --mic.");
            }

            if (othersCapture is not null && me.ID == others.ID)
            {
                throw new LabUsageException("--others-capture needs --me and --others to be different devices.");
            }

            var passMicrophone = arguments.HasFlag("--pass-mic");
            if (passMicrophone && (mic is null || feed is not null))
            {
                throw new LabUsageException("--pass-mic passes a real microphone through live, so it needs --mic and no --mic-feed.");
            }

            var guarded = new List<(string Id, string Name, string Reason)>();
            void Guard(MMDevice device, string reason)
            {
                var index = guarded.FindIndex(entry => entry.Id == device.ID);
                if (index < 0)
                {
                    guarded.Add((device.ID, device.FriendlyName, reason));
                }
                else
                {
                    guarded[index] = (device.ID, guarded[index].Name, $"{guarded[index].Reason}, {reason}");
                }
            }

            foreach (var name in arguments.GetValues("--guard"))
            {
                using var device = LabDevices.Find(enumerator, name, DataFlow.Capture);
                Guard(device, "--guard");
            }

            // What is played into others reaches whoever records its far end: the recording named
            // by --others-capture, and every recording endpoint of the same device (a virtual
            // cable's two ends share a device name, "VB-Audio Virtual Cable").
            if (othersCapture is not null)
            {
                Guard(othersCapture, "--others-capture");
            }

            EndpointSelection? farEnd = null;
            foreach (var device in SameDeviceRecordings(enumerator, others))
            {
                using (device)
                {
                    farEnd ??= Select(device);
                    Guard(device, "same device as --others");
                }
            }

            // The fed tone reaches whoever records from the microphone, so the microphone is guarded too.
            if (mic is not null && feed is not null)
            {
                Guard(mic, "fed by --mic-feed");
            }

            var configuration = new AudioEngineConfiguration
            {
                Me = Select(me),
                Others = Select(others),
                Microphone = mic is null ? EndpointSelection.None : Select(mic),
                BufferDuration = Milliseconds(arguments, "--buffer-ms", AudioEngineConfiguration.DefaultBufferDuration, AudioEngineConfiguration.MinBufferDuration, AudioEngineConfiguration.MaxBufferDuration),
                MicrophoneQueueDuration = Milliseconds(arguments, "--mic-queue-ms", AudioEngineConfiguration.DefaultMicrophoneQueueDuration, AudioEngineConfiguration.MinMicrophoneQueueDuration, AudioEngineConfiguration.MaxMicrophoneQueueDuration),
            };

            return new AudioRig(enumerator, devices)
            {
                MeDevice = me,
                OthersDevice = others,
                MicrophoneDevice = mic,
                MicrophoneFeedDevice = feed,
                MicrophoneFeedDbfs = arguments.GetDouble("--mic-feed-dbfs", TestToneDbfs, -90, TestToneDbfs),
                OthersCaptureDevice = othersCapture,
                OthersFarEnd = farEnd,
                Configuration = configuration,
                GuardedDevices = guarded,
                Unguarded = arguments.HasFlag("--unguarded"),
                PassMicrophone = passMicrophone,
            };
        }
        catch
        {
            foreach (var device in devices)
            {
                device.Dispose();
            }

            enumerator.Dispose();
            throw;
        }
    }

    /// <summary>Prints what will be used, and who records from each guarded endpoint.</summary>
    public void Describe(TextWriter output)
    {
        output.WriteLine($"Lab process ID: {Environment.ProcessId}");
        output.WriteLine($"me:         {MeDevice.FriendlyName}");
        output.WriteLine($"others:     {OthersDevice.FriendlyName}");
        output.WriteLine($"microphone: {MicrophoneDevice?.FriendlyName ?? "none"}{MicrophoneUse()}");
        if (MicrophoneFeedDevice is not null)
        {
            output.WriteLine($"mic feed:   {MicrophoneToneHz} Hz at {MicrophoneFeedDbfs} dBFS into {MicrophoneFeedDevice.FriendlyName}; " +
                $"the microphone's own level adds {AudioReport.Db(MicrophoneGainDb)} dB");
        }

        if (OthersCaptureDevice is not null)
        {
            output.WriteLine($"others at:  {OthersCaptureDevice.FriendlyName} (recorded to check the others output end to end)");
        }

        output.WriteLine($"buffer:     {Configuration.BufferDuration.TotalMilliseconds} ms requested; microphone queue {Configuration.MicrophoneQueueDuration.TotalMilliseconds} ms");
        foreach (var (id, name, reason) in GuardedDevices)
        {
            var sessions = CaptureSessionGuard.ListSessions(_enumerator, id);
            output.WriteLine($"guarded:    {name} ({reason}): {(sessions.Count == 0 ? "no capture sessions" : string.Join(", ", sessions))}");
        }

        if (GuardedDevices.Count == 0)
        {
            output.WriteLine(Unguarded
                ? $"guarded:    nothing (--unguarded: make sure no program records what is played into '{OthersDevice.FriendlyName}')"
                : $"guarded:    nothing: no recording endpoint is known to receive '{OthersDevice.FriendlyName}' (pass --guard <recording device>, or --unguarded if nothing can record it)");
        }
    }

    /// <summary>
    /// Checks the guarded endpoints and starts the guard's watch, then the tone feed, the engine and
    /// the recordings of the outputs.
    /// </summary>
    /// <param name="monitorOutputs">Whether to record what reached each output.</param>
    /// <param name="recordOwnSoundAtMe">
    /// Whether the me side records only the Lab's own sound (process loopback), so that other programs
    /// playing to the same headset are not heard as glitches. It then holds everything the Lab plays,
    /// on every device. Otherwise the me device is recorded by loopback, with every program's sound.
    /// </param>
    /// <param name="output">Receives a line for every change of a device from now on.</param>
    /// <returns><see langword="null"/> when started, otherwise why the guard refused to start.</returns>
    /// <exception cref="InvalidOperationException">A device could not be opened.</exception>
    public async Task<string?> StartAsync(bool monitorOutputs, bool recordOwnSoundAtMe, TextWriter output)
    {
        if (GuardedDevices.Count == 0 && !Unguarded)
        {
            return $"nothing is guarded, and no recording endpoint is known to receive '{OthersDevice.FriendlyName}'. " +
                "Pass --guard <recording device> for its far end, or --unguarded if nothing can record it";
        }

        var guarded = GuardedDevices.Select(device => (device.Id, device.Name)).ToList();
        if (CaptureSessionGuard.Check(guarded) is { } refusal)
        {
            return refusal;
        }

        // The watch runs before anything plays, so a recorder that starts while the devices open
        // is caught too.
        Start(new CaptureSessionGuard(guarded, OnGuardTripped)).StartWatching();

        // Muted before the engine starts, so that not one sample of a real microphone reaches
        // others. The queues still run and are measured.
        if (MicrophoneMuted)
        {
            Engine.SetChannelMuted(EngineChannel.Microphone, true);
        }

        if (MicrophoneFeedDevice is not null)
        {
            var feeder = Start(ToneFeeder.Start(MicrophoneFeedDevice, MicrophoneToneHz, MicrophoneFeedDbfs));
            lock (_tripGate)
            {
                if (_hasTripped)
                {
                    feeder.Dispose();
                }
                else
                {
                    _feeder = feeder;
                }
            }
        }

        Endpoints = new EndpointLog(output);
        Engine.EndpointStatusChanged += (_, status) => Endpoints.Add(status);
        await Engine.StartAsync(Configuration).ConfigureAwait(false);

        // The engine goes on without a device that does not open; a test needs all of them.
        foreach (var role in Enum.GetValues<EndpointRole>())
        {
            var status = Engine.GetEndpointStatus(role);
            if (status.State != EndpointState.Running && status.Problem != EndpointProblem.NotSelected)
            {
                throw new InvalidOperationException(
                    $"The {EndpointLog.Name(role)} device '{status.DeviceName}' did not open: {EndpointLog.Describe(status)}.");
            }
        }

        if (monitorOutputs)
        {
            MeRecordsOwnSound = recordOwnSoundAtMe;
            MeMonitor = Start(recordOwnSoundAtMe
                ? await SignalMonitor.StartOwnLoopbackAsync().ConfigureAwait(false)
                : SignalMonitor.StartLoopback(MeDevice));
            MicrophoneMonitor = MicrophoneDevice is not null && MicrophoneFeedDevice is not null
                ? Start(SignalMonitor.StartCapture(MicrophoneDevice))
                : null;
            OthersMonitor = OthersCaptureDevice is not null
                ? Start(SignalMonitor.StartCapture(OthersCaptureDevice))
                : OutputsShareDevice ? null : Start(SignalMonitor.StartLoopback(OthersDevice));
            OthersSentMonitor = OthersCaptureDevice is not null ? Start(SignalMonitor.StartLoopback(OthersDevice)) : null;
        }

        return null;
    }

    /// <summary>Plays a steady test tone on one output until it is stopped.</summary>
    public VoiceId PlayTone(int frequencyHz, EndpointRole output) => Engine.PlaySound(
        ToneGenerator.CreateLoopingTone(frequencyHz, TestToneDbfs, TimeSpan.FromSeconds(1)),
        new PlayOptions
        {
            MeSend = output == EndpointRole.Me ? 1 : 0,
            OthersSend = output == EndpointRole.Others ? 1 : 0,
            Loop = true,
        }).Voice;

    public async ValueTask DisposeAsync()
    {
        // The engine first, so that nothing more is sent anywhere.
        await Engine.DisposeAsync().ConfigureAwait(false);
        for (var i = _running.Count - 1; i >= 0; i--)
        {
            _running[i].Dispose();
        }

        foreach (var device in _devices)
        {
            device.Dispose();
        }

        _enumerator.Dispose();
        _tripped.Dispose();
    }

    /// <summary>
    /// Finds the active recording endpoints that belong to the same device as <paramref name="render"/>:
    /// the same device name (PKEY_DeviceInterface_FriendlyName), such as both ends of a virtual cable.
    /// </summary>
    private static List<MMDevice> SameDeviceRecordings(MMDeviceEnumerator enumerator, MMDevice render)
    {
        var name = render.DeviceFriendlyName;
        var matches = new List<MMDevice>();
        foreach (var capture in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            if (!string.IsNullOrWhiteSpace(name) && string.Equals(capture.DeviceFriendlyName, name, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(capture);
            }
            else
            {
                capture.Dispose();
            }
        }

        return matches;
    }

    private static EndpointSelection Select(MMDevice device) => EndpointSelection.Device(device.ID, device.FriendlyName);

    private static MMDevice Keep(List<MMDevice> devices, MMDevice device)
    {
        devices.Add(device);
        return device;
    }

    private static TimeSpan Milliseconds(LabArguments arguments, string name, TimeSpan defaultValue, TimeSpan min, TimeSpan max) =>
        TimeSpan.FromMilliseconds(arguments.GetInt(name, (int)defaultValue.TotalMilliseconds, (int)min.TotalMilliseconds, (int)max.TotalMilliseconds));

    private T Start<T>(T disposable)
        where T : IDisposable
    {
        _running.Add(disposable);
        return disposable;
    }

    private string MicrophoneUse() => MicrophoneDevice is null
        ? string.Empty
        : MicrophoneFeedDevice is not null
            ? " (fed a test tone, passed through to others)"
            : PassMicrophone
                ? " (passed through live to others: --pass-mic)"
                : " (muted in the mix from the start: its queues are measured, its sound goes nowhere)";

    // On the guard's thread.
    private void OnGuardTripped(string reason)
    {
        // Silence both outputs at once and stop the feed; the command then closes the engine.
        lock (_tripGate)
        {
            Engine.SetChannelMuted(EngineChannel.Sounds, true);
            Engine.SetChannelMuted(EngineChannel.Microphone, true);
            _feeder?.Dispose();
            Volatile.Write(ref _guardReason, reason);
            _hasTripped = true;
        }

        _tripped.Cancel();
    }
}
