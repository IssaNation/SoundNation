using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// Glitch counters and timings for one output, written by its audio thread at every callback and
/// read by any thread. Single writer, no locks, no allocation.
/// </summary>
internal sealed class RenderMonitor
{
    /// <summary>The first callbacks include thread start-up, the initial buffer fill and its burst; none are counted.</summary>
    public const int WarmUpCallbacks = 8;

    // A request this many device periods after the previous one counts as late.
    private const double LateFactor = 1.5;

    private readonly long _timestampFrequency;
    private readonly long _periodTicks;
    private int _bufferFrames;
    private long _callbacks;
    private long _underruns;
    private long _lateCallbacks;
    private long _lastTimestamp;
    private long _allocatedBytes;
    private int _threadPriority = int.MinValue;
    private double _latencyMilliseconds = double.NaN;

    public RenderMonitor(TimeSpan period, long timestampFrequency)
    {
        _timestampFrequency = timestampFrequency;
        _periodTicks = (long)(period.TotalSeconds * timestampFrequency);
        PeriodMilliseconds = period.TotalMilliseconds;
    }

    public WindowedRange CallbackInterval { get; } = new();

    public WindowedRange Headroom { get; } = new();

    public WindowedRange Latency { get; } = new();

    public long Callbacks => Volatile.Read(ref _callbacks);

    public long Underruns => Volatile.Read(ref _underruns);

    public long LateCallbacks => Volatile.Read(ref _lateCallbacks);

    public double BufferMilliseconds => Volatile.Read(ref _bufferFrames) is var frames and > 0
        ? AudioEngineFormat.ToMilliseconds(frames)
        : double.NaN;

    /// <summary>Gets the device's default period.</summary>
    public double PeriodMilliseconds { get; }

    public long AllocatedBytes => Volatile.Read(ref _allocatedBytes);

    public int ThreadPriority => Volatile.Read(ref _threadPriority);

    public double LatencyMilliseconds => Volatile.Read(ref _latencyMilliseconds);

    public bool IsWarmedUp => _callbacks > WarmUpCallbacks;

    /// <summary>
    /// Records one request from the device. In event-driven shared mode NAudio asks for exactly the
    /// free part of the device buffer, so the first request (the initial fill) is the buffer size,
    /// and buffer minus request is what was still queued: zero means the device ran empty.
    /// </summary>
    /// <remarks>
    /// Nothing is counted during the warm-up callbacks: some endpoints take the whole initial fill
    /// at once when the stream starts, and the first events arrive irregularly. That is start-up,
    /// not a glitch, and it would hide the steady-state minimum headroom.
    /// </remarks>
    public void OnCallback(int requestedFrames, long timestamp)
    {
        var callback = _callbacks + 1;
        if (callback == 1)
        {
            Volatile.Write(ref _bufferFrames, requestedFrames);
            Volatile.Write(ref _threadPriority, NativeMethods.GetCurrentThreadPriority());
        }
        else if (callback > WarmUpCallbacks)
        {
            var queued = Math.Max(0, _bufferFrames - requestedFrames);
            Headroom.Add(AudioEngineFormat.ToMilliseconds(queued));
            if (queued == 0)
            {
                Volatile.Write(ref _underruns, _underruns + 1);
            }

            var interval = timestamp - _lastTimestamp;
            CallbackInterval.Add(interval * 1000.0 / _timestampFrequency);
            if (_periodTicks > 0 && interval > _periodTicks * LateFactor)
            {
                Volatile.Write(ref _lateCallbacks, _lateCallbacks + 1);
            }
        }

        _lastTimestamp = timestamp;
        Volatile.Write(ref _callbacks, callback);
    }

    /// <summary>Records the bytes the thread allocated in one callback. The warm-up is left out here too.</summary>
    public void OnAllocated(long bytes)
    {
        if (IsWarmedUp && bytes != 0)
        {
            Volatile.Write(ref _allocatedBytes, _allocatedBytes + bytes);
        }
    }

    public void OnLatency(double milliseconds)
    {
        Volatile.Write(ref _latencyMilliseconds, milliseconds);
        Latency.Add(milliseconds);
    }

    public void RequestWindowReset()
    {
        CallbackInterval.RequestReset();
        Headroom.RequestReset();
        Latency.RequestReset();
    }
}
