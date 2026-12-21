using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// The open devices of one engine run, from <see cref="AudioEngine.StartAsync"/> to
/// <see cref="AudioEngine.StopAsync"/>: two outputs and an optional microphone.
/// </summary>
internal sealed class EngineSession : IDisposable
{
    // The queue reserves room for a stall this long beyond its target before audio is dropped.
    private static readonly TimeSpan QueueHeadroom = TimeSpan.FromMilliseconds(250);

    private readonly List<IDisposable> _resources = [];
    private long _meCommandsDropped;
    private long _othersCommandsDropped;

    private EngineSession(WasapiRenderOutput me, WasapiRenderOutput others, WasapiMicrophoneInput? microphone)
    {
        Me = me;
        Others = others;
        Microphone = microphone;
    }

    public WasapiRenderOutput Me { get; }

    public WasapiRenderOutput Others { get; }

    public WasapiMicrophoneInput? Microphone { get; }

    /// <summary>Opens and starts every device, or none: on failure all that was opened is closed again.</summary>
    public static EngineSession Open(AudioEngineOptions options, MixerParameters parameters, AudioEngineMeters meters)
    {
        var resources = new List<IDisposable>();
        try
        {
            var enumerator = Track(resources, new MMDeviceEnumerator());
            var meDevice = Track(resources, GetDevice(enumerator, options.MeDeviceId, DataFlow.Render, "\"me\" output"));
            var othersDevice = Track(resources, GetDevice(enumerator, options.OthersDeviceId, DataFlow.Render, "\"others\" output"));
            var microphoneDevice = options.MicrophoneDeviceId is { } microphoneId
                ? Track(resources, GetDevice(enumerator, microphoneId, DataFlow.Capture, "microphone"))
                : null;

            DriftCorrector? meQueue = null;
            DriftCorrector? othersQueue = null;
            WasapiMicrophoneInput? microphone = null;
            if (microphoneDevice is not null)
            {
                var targetFrames = AudioEngineFormat.ToFrames(options.MicrophoneQueueDuration);
                var capacityFrames = targetFrames + AudioEngineFormat.ToFrames(QueueHeadroom) + OutputMixer.MaxBlockFrames;
                var meRing = new AudioRingBuffer(capacityFrames);
                var othersRing = new AudioRingBuffer(capacityFrames);
                meQueue = new DriftCorrector(meRing, targetFrames, OutputMixer.MaxBlockFrames);
                othersQueue = new DriftCorrector(othersRing, targetFrames, OutputMixer.MaxBlockFrames);

                // The capture buffer only bounds how much can pile up while the thread is stalled; event
                // mode still delivers every device period, so a long one adds no delay.
                var captureBuffer = TimeSpan.FromTicks(Math.Max(TimeSpan.FromMilliseconds(100).Ticks, options.BufferDuration.Ticks * 2));
                microphone = Track(resources, new WasapiMicrophoneInput(microphoneDevice, [meRing, othersRing], meters.Microphone, captureBuffer));
            }

            var me = Track(resources, new WasapiRenderOutput(
                meDevice,
                new OutputMixer(AudioOutputs.Me, parameters, meters.Me, meQueue, RenderMonitor.WarmUpCallbacks),
                options.BufferDuration));
            var others = Track(resources, new WasapiRenderOutput(
                othersDevice,
                new OutputMixer(AudioOutputs.Others, parameters, meters.Others, othersQueue, RenderMonitor.WarmUpCallbacks),
                options.BufferDuration));

            // The microphone first, so its queues are filling by the time the outputs read them.
            microphone?.Start();
            me.Start();
            others.Start();

            var session = new EngineSession(me, others, microphone);

            // Streams close before the devices and the enumerator they came from.
            resources.Reverse();
            session._resources.AddRange(resources);
            return session;
        }
        catch (Exception exception)
        {
            resources.Reverse();
            DisposeAll(resources);
            if (exception is COMException or UnauthorizedAccessException or InvalidCastException)
            {
                // The audio service is missing or a device refused the stream (in use, unplugged).
                throw new InvalidOperationException($"The audio devices could not be opened: {exception.Message}", exception);
            }

            throw;
        }
    }

    /// <summary>Sends a command to the audio thread of each output in <paramref name="outputs"/>. Callers serialize.</summary>
    public void Send(in EngineCommand command, AudioOutputs outputs)
    {
        if (outputs.HasFlag(AudioOutputs.Me) && !Me.Mixer.Commands.TryEnqueue(command))
        {
            Interlocked.Increment(ref _meCommandsDropped);
        }

        if (outputs.HasFlag(AudioOutputs.Others) && !Others.Mixer.Commands.TryEnqueue(command))
        {
            Interlocked.Increment(ref _othersCommandsDropped);
        }
    }

    public AudioEngineStatistics GetStatistics() => new()
    {
        IsRunning = true,
        Me = Describe(Me, Volatile.Read(ref _meCommandsDropped)),
        Others = Describe(Others, Volatile.Read(ref _othersCommandsDropped)),
        Microphone = Microphone?.GetStatistics() ?? default,
    };

    public void ResetWindows()
    {
        Me.Monitor.RequestWindowReset();
        Others.Monitor.RequestWindowReset();
        Me.Mixer.Microphone?.Level.RequestReset();
        Others.Mixer.Microphone?.Level.RequestReset();
        Microphone?.PacketInterval.RequestReset();
    }

    public void Dispose() => DisposeAll(_resources);

    private static OutputStatistics Describe(WasapiRenderOutput output, long commandsDropped)
    {
        var monitor = output.Monitor;
        return new OutputStatistics
        {
            IsPlaying = monitor.IsPlaying,
            Error = monitor.Error,
            BufferMilliseconds = monitor.BufferMilliseconds,
            PeriodMilliseconds = monitor.PeriodMilliseconds,
            Callbacks = monitor.Callbacks,
            Underruns = monitor.Underruns,
            LateCallbacks = monitor.LateCallbacks,
            MaxCallbackIntervalMilliseconds = monitor.CallbackInterval.Max,
            MinHeadroomMilliseconds = monitor.Headroom.Min,
            LatencyMilliseconds = monitor.LatencyMilliseconds,
            MinLatencyMilliseconds = monitor.Latency.Min,
            MaxLatencyMilliseconds = monitor.Latency.Max,
            ActiveVoices = output.Mixer.ActiveVoices,
            VoicesRejected = output.Mixer.VoicesRejected,
            CommandsDropped = commandsDropped,
            LimiterGain = output.Mixer.LimiterGain,
            AudioThreadAllocatedBytes = monitor.AllocatedBytes,
            AudioThreadPriority = monitor.ThreadPriority,
            MicrophoneQueue = Describe(output.Mixer.Microphone),
        };
    }

    private static MicrophoneQueueStatistics Describe(DriftCorrector? queue) => queue is null
        ? default
        : new MicrophoneQueueStatistics
        {
            IsRunning = queue.IsRunning,
            TargetMilliseconds = AudioEngineFormat.ToMilliseconds(queue.TargetFrames),
            LevelMilliseconds = AudioEngineFormat.ToMilliseconds(queue.SmoothedLevelFrames),
            MinLevelMilliseconds = AudioEngineFormat.ToMilliseconds(queue.Level.Min),
            MaxLevelMilliseconds = AudioEngineFormat.ToMilliseconds(queue.Level.Max),
            CorrectionPpm = (queue.Ratio - 1) * 1e6,
            Underruns = queue.Underruns,
            Resyncs = queue.Resyncs,
        };

    private static MMDevice GetDevice(MMDeviceEnumerator enumerator, string id, DataFlow flow, string role)
    {
        MMDevice device;
        try
        {
            device = enumerator.GetDevice(id);
        }
        catch (COMException exception)
        {
            throw new InvalidOperationException($"The {role} device is not available: {id}", exception);
        }

        try
        {
            if (device.DataFlow != flow)
            {
                throw new InvalidOperationException(
                    $"The {role} device must be a {(flow == DataFlow.Render ? "playback" : "recording")} device: {id}");
            }

            if (device.State != DeviceState.Active)
            {
                throw new InvalidOperationException($"The {role} device is {device.State}, not active: {id}");
            }

            return device;
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    private static T Track<T>(List<IDisposable> resources, T resource)
        where T : IDisposable
    {
        resources.Add(resource);
        return resource;
    }

    // Best effort: one failing Dispose must not leave the other devices open.
    private static void DisposeAll(List<IDisposable> resources)
    {
        foreach (var resource in resources)
        {
            try
            {
                resource.Dispose();
            }
            catch (COMException)
            {
                // A device that disappeared fails to close; there is nothing left to release.
            }
        }

        resources.Clear();
    }
}
