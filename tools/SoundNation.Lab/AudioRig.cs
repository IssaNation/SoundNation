using NAudio.CoreAudioApi;
using SoundNation.Audio;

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

    private readonly MMDeviceEnumerator _enumerator;
    private readonly List<MMDevice> _devices;

    // Started in StartAsync; stopped in reverse order.
    private readonly List<IDisposable> _running = [];
    private readonly CancellationTokenSource _tripped = new();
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

    public required AudioEngineOptions Options { get; init; }

    /// <summary>Gets the recording endpoints that must stay free of other programs while the test runs.</summary>
    public required IReadOnlyList<(string Id, string Name)> GuardedDevices { get; init; }

    public AudioEngine Engine { get; } = new();

    public SignalMonitor? MeMonitor { get; private set; }

    /// <summary>
    /// Gets a second recording of the fed microphone, straight from the device, or <see langword="null"/>.
    /// A glitch there comes from the feed or the virtual device, not from the engine.
    /// </summary>
    public SignalMonitor? MicrophoneMonitor { get; private set; }

    /// <summary>Gets the recording of the others output, or <see langword="null"/> when it is the same device as me.</summary>
    public SignalMonitor? OthersMonitor { get; private set; }

    /// <summary>
    /// Gets the gain of the microphone endpoint itself (its volume in Windows, read only), in dB.
    /// A fed tone arrives at the feed level plus this.
    /// </summary>
    public double MicrophoneGainDb => MicrophoneDevice?.AudioEndpointVolume.MasterVolumeLevel ?? 0;

    /// <summary>Gets the level the fed microphone tone should arrive at, in dBFS.</summary>
    public double ExpectedMicrophoneDbfs => MicrophoneFeedDbfs + MicrophoneGainDb;

    /// <summary>Gets a value indicating whether both outputs are recorded together, as one signal.</summary>
    public bool OutputsRecordedTogether => OthersMonitor is null;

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

            var guarded = new List<(string Id, string Name)>();
            foreach (var name in arguments.GetValues("--guard"))
            {
                using var device = LabDevices.Find(enumerator, name, DataFlow.Capture);
                guarded.Add((device.ID, device.FriendlyName));
            }

            // The fed tone reaches whoever records from the microphone, so the microphone is guarded too.
            if (mic is not null && feed is not null && !guarded.Any(device => device.Id == mic.ID))
            {
                guarded.Add((mic.ID, mic.FriendlyName));
            }

            var options = new AudioEngineOptions
            {
                MeDeviceId = me.ID,
                OthersDeviceId = others.ID,
                MicrophoneDeviceId = mic?.ID,
                BufferDuration = Milliseconds(arguments, "--buffer-ms", AudioEngineOptions.DefaultBufferDuration, AudioEngineOptions.MinBufferDuration, AudioEngineOptions.MaxBufferDuration),
                MicrophoneQueueDuration = Milliseconds(arguments, "--mic-queue-ms", AudioEngineOptions.DefaultMicrophoneQueueDuration, AudioEngineOptions.MinMicrophoneQueueDuration, AudioEngineOptions.MaxMicrophoneQueueDuration),
            };

            return new AudioRig(enumerator, devices)
            {
                MeDevice = me,
                OthersDevice = others,
                MicrophoneDevice = mic,
                MicrophoneFeedDevice = feed,
                MicrophoneFeedDbfs = arguments.GetDouble("--mic-feed-dbfs", TestToneDbfs, -90, TestToneDbfs),
                OthersCaptureDevice = othersCapture,
                Options = options,
                GuardedDevices = guarded,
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
        output.WriteLine($"microphone: {MicrophoneDevice?.FriendlyName ?? "none"}");
        if (MicrophoneFeedDevice is not null)
        {
            output.WriteLine($"mic feed:   {MicrophoneToneHz} Hz at {MicrophoneFeedDbfs} dBFS into {MicrophoneFeedDevice.FriendlyName}; " +
                $"the microphone's own level adds {AudioReport.Db(MicrophoneGainDb)} dB");
        }

        if (OthersCaptureDevice is not null)
        {
            output.WriteLine($"others at:  {OthersCaptureDevice.FriendlyName} (recorded to check the others output end to end)");
        }

        output.WriteLine($"buffer:     {Options.BufferDuration.TotalMilliseconds} ms requested; microphone queue {Options.MicrophoneQueueDuration.TotalMilliseconds} ms");
        foreach (var (id, name) in GuardedDevices)
        {
            var sessions = CaptureSessionGuard.ListSessions(_enumerator, id);
            output.WriteLine($"guarded:    {name}: {(sessions.Count == 0 ? "no capture sessions" : string.Join(", ", sessions))}");
        }

        if (GuardedDevices.Count == 0)
        {
            output.WriteLine("guarded:    nothing (pass --guard <recording device> for the far end of a virtual cable)");
        }
    }

    /// <summary>
    /// Checks the guarded endpoints, then starts the tone feed, the engine, the recordings of the
    /// outputs and the guard's watch.
    /// </summary>
    /// <returns><see langword="null"/> when started, otherwise why the guard refused to start.</returns>
    public async Task<string?> StartAsync(bool monitorOutputs, CancellationToken cancellationToken)
    {
        if (CaptureSessionGuard.Check(GuardedDevices) is { } refusal)
        {
            return refusal;
        }

        if (MicrophoneFeedDevice is not null)
        {
            Start(ToneFeeder.Start(MicrophoneFeedDevice, MicrophoneToneHz, MicrophoneFeedDbfs));
        }

        await Engine.StartAsync(Options, cancellationToken).ConfigureAwait(false);

        if (monitorOutputs)
        {
            MeMonitor = Start(SignalMonitor.StartLoopback(MeDevice));
            MicrophoneMonitor = MicrophoneDevice is not null && MicrophoneFeedDevice is not null
                ? Start(SignalMonitor.StartCapture(MicrophoneDevice))
                : null;
            OthersMonitor = OthersCaptureDevice is not null
                ? Start(SignalMonitor.StartCapture(OthersCaptureDevice))
                : OutputsShareDevice ? null : Start(SignalMonitor.StartLoopback(OthersDevice));
        }

        Start(new CaptureSessionGuard(GuardedDevices, OnGuardTripped)).StartWatching();
        return null;
    }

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

    // On the guard's thread.
    private void OnGuardTripped(string reason)
    {
        // Silence both outputs at once and stop the feed; the command then closes the engine.
        Engine.SetChannelMuted(EngineChannel.Sounds, true);
        Engine.SetChannelMuted(EngineChannel.Microphone, true);
        foreach (var feeder in _running.OfType<ToneFeeder>())
        {
            feeder.Dispose();
        }

        Volatile.Write(ref _guardReason, reason);
        _tripped.Cancel();
    }
}
