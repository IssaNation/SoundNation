using System.Diagnostics;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Wasapi;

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

    private readonly int _sampleRate;
    private long _periodTicks;
    private double _periodMilliseconds = double.NaN;
    private int _bufferFrames;
    private long _callbacks;
    private long _underruns;
    private long _lateCallbacks;
    private long _lastTimestamp;
    private long _allocatedAtLastCallback;
    private long _allocatedBytes;
    private int _threadPriority = int.MinValue;
    private double _latencyMilliseconds = double.NaN;
    private bool _isPlaying;
    private string? _error;

    public RenderMonitor(int sampleRate = AudioEngineFormat.SampleRate)
    {
        _sampleRate = sampleRate;
    }

    public WindowedRange CallbackInterval { get; } = new();

    public WindowedRange Headroom { get; } = new();

    public WindowedRange Latency { get; } = new();

    public long Callbacks => Volatile.Read(ref _callbacks);

    public long Underruns => Volatile.Read(ref _underruns);

    public long LateCallbacks => Volatile.Read(ref _lateCallbacks);

    public double BufferMilliseconds => Volatile.Read(ref _bufferFrames) is var frames and > 0
        ? frames * 1000.0 / _sampleRate
        : double.NaN;

    public double PeriodMilliseconds => Volatile.Read(ref _periodMilliseconds);

    public long AllocatedBytes => Volatile.Read(ref _allocatedBytes);

    public int ThreadPriority => Volatile.Read(ref _threadPriority);

    public double LatencyMilliseconds => Volatile.Read(ref _latencyMilliseconds);

    public bool IsPlaying => Volatile.Read(ref _isPlaying);

    public string? Error => Volatile.Read(ref _error);

    public bool IsWarmedUp => _callbacks > WarmUpCallbacks;

    /// <summary>Set before the stream starts, from the device's default period.</summary>
    public void SetPeriod(TimeSpan period)
    {
        _periodTicks = (long)(period.TotalSeconds * Stopwatch.Frequency);
        Volatile.Write(ref _periodMilliseconds, period.TotalMilliseconds);
    }

    public void SetPlaying(bool playing) => Volatile.Write(ref _isPlaying, playing);

    public void SetError(string error) => Volatile.Write(ref _error, error);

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
    public void OnCallback(int requestedFrames, long timestamp, long threadAllocatedBytes)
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
            Headroom.Add(queued * 1000.0 / _sampleRate);
            if (queued == 0)
            {
                Volatile.Write(ref _underruns, _underruns + 1);
            }

            var interval = timestamp - _lastTimestamp;
            CallbackInterval.Add(interval * 1000.0 / Stopwatch.Frequency);
            if (_periodTicks > 0 && interval > _periodTicks * LateFactor)
            {
                Volatile.Write(ref _lateCallbacks, _lateCallbacks + 1);
            }

            Volatile.Write(ref _allocatedBytes, _allocatedBytes + (threadAllocatedBytes - _allocatedAtLastCallback));
        }

        _allocatedAtLastCallback = threadAllocatedBytes;
        _lastTimestamp = timestamp;
        Volatile.Write(ref _callbacks, callback);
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
