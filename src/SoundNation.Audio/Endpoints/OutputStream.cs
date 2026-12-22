using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// One opening of an output: the device, on its own clock and audio thread, and the mixer that fills it.
/// </summary>
internal sealed class OutputStream : IEndpointStream, IRenderCallback
{
    private readonly IRenderDevice _device;
    private readonly RenderMonitor _monitor;
    private readonly Action<Exception?> _onStopped;
    private readonly TimeProvider _time;
    private DriftCorrector? _voiceQueue;
    private long _framesWritten;
    private bool _clockFailed;
    private bool _stopped;
    private bool _disposing;

    public OutputStream(
        EndpointDescription description,
        IRenderDevice device,
        OutputMixer mixer,
        Action<Exception?> onStopped,
        TimeProvider time)
    {
        Description = description;
        _device = device;
        Mixer = mixer;
        _onStopped = onStopped;
        _time = time;
        _monitor = new RenderMonitor(device.Period, time.TimestampFrequency);
    }

    /// <inheritdoc/>
    public EndpointDescription Description { get; }

    public OutputMixer Mixer { get; }

    /// <summary>Gets the queue that brings the voice here, or <see langword="null"/>.</summary>
    public DriftCorrector? VoiceQueue => Volatile.Read(ref _voiceQueue);

    /// <summary>Gets a value indicating whether the device asks for audio.</summary>
    public bool IsPlaying => !Volatile.Read(ref _stopped);

    public void Start() => _device.Start(this);

    /// <summary>Sets the queue that brings the voice here, or <see langword="null"/> for none. Control side.</summary>
    public void SetVoiceQueue(DriftCorrector? queue)
    {
        Volatile.Write(ref _voiceQueue, queue);
        Mixer.SetMicrophone(queue);
        if (!IsPlaying)
        {
            // It stopped while this was going on, and may not have seen the new queue.
            queue?.Close();
        }
    }

    /// <inheritdoc/>
    public void Render(Span<float> interleaved)
    {
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        _monitor.OnCallback(interleaved.Length / AudioEngineFormat.ChannelCount, _time.GetTimestamp());

        Mixer.Render(interleaved);
        _framesWritten += interleaved.Length / AudioEngineFormat.ChannelCount;

        // The clock is read from the third callback on, after the stream has started, so that
        // NAudio's one-time creation of the clock client falls inside the warm-up callbacks whose
        // allocations are not counted. Only steady-state values are recorded.
        if (_monitor.Callbacks > 2 && !_clockFailed)
        {
            MeasureLatency();
        }

        _monitor.OnAllocated(GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
    }

    /// <inheritdoc/>
    public void OnStopped(Exception? exception)
    {
        Volatile.Write(ref _stopped, true);

        // Nothing reads this output's microphone queue any more. Without this the queue would fill
        // within half a second and every microphone packet after that would count as an overrun.
        VoiceQueue?.Close();
        if (!Volatile.Read(ref _disposing))
        {
            _onStopped(exception);
        }
    }

    public OutputStatistics GetStatistics() => new()
    {
        IsPlaying = IsPlaying,
        BufferMilliseconds = _monitor.BufferMilliseconds,
        PeriodMilliseconds = _monitor.PeriodMilliseconds,
        Callbacks = _monitor.Callbacks,
        Underruns = _monitor.Underruns,
        LateCallbacks = _monitor.LateCallbacks,
        MaxCallbackIntervalMilliseconds = _monitor.CallbackInterval.Max,
        MinHeadroomMilliseconds = _monitor.Headroom.Min,
        LatencyMilliseconds = _monitor.LatencyMilliseconds,
        MinLatencyMilliseconds = _monitor.Latency.Min,
        MaxLatencyMilliseconds = _monitor.Latency.Max,
        ActiveVoices = Mixer.ActiveVoices,
        LimiterGain = Mixer.LimiterGain,
        AudioThreadAllocatedBytes = _monitor.AllocatedBytes,
        AudioThreadPriority = _monitor.ThreadPriority,
        MicrophoneQueue = Describe(VoiceQueue),
    };

    public void ResetWindows()
    {
        _monitor.RequestWindowReset();
        VoiceQueue?.Level.RequestReset();
    }

    /// <summary>Fades out and closes the device. Blocks until its audio thread has ended.</summary>
    public void Dispose()
    {
        Volatile.Write(ref _disposing, true);
        if (IsPlaying)
        {
            Mixer.FadeOutForClosing();
            _device.Drain();
        }

        _device.Dispose();
        Volatile.Write(ref _stopped, true);
    }

    public static MicrophoneQueueStatistics Describe(DriftCorrector? queue) => queue is null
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

    // The device clock says how much has reached the endpoint; everything written beyond that is
    // still waiting, in the device buffer or inside the Windows audio engine.
    private void MeasureLatency()
    {
        var played = _device.GetPlayedFrames();
        if (played < 0)
        {
            _clockFailed = true;
        }
        else if (_monitor.IsWarmedUp)
        {
            _monitor.OnLatency(AudioEngineFormat.ToMilliseconds(_framesWritten - played));
        }
    }
}
