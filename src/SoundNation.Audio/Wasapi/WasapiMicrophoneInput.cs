using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// The microphone: a WASAPI shared-mode capture stream on its own audio thread (NAudio's
/// <see cref="WasapiRecorder"/>), converted by Windows to the engine format and written into one
/// queue per output. Each output reads its queue at its own clock through a <see cref="DriftCorrector"/>.
/// </summary>
internal sealed class WasapiMicrophoneInput : IDisposable
{
    private const int WarmUpPackets = 8;

    private readonly MMDevice _device;
    private readonly AudioRingBuffer[] _queues;
    private readonly PeakMeter _meter;
    private readonly int _bufferMilliseconds;
    private WasapiRecorder? _recorder;

    // Written only by the capture thread.
    private long _packets;
    private long _discontinuities;
    private long _overruns;
    private long _droppedFrames;
    private long _lastTimestamp;
    private long _lastDevicePosition;
    private int _lastFrames;
    private long _allocatedAtLastPacket;
    private long _allocatedBytes;
    private int _threadPriority = int.MinValue;
    private bool _isCapturing;
    private string? _error;

    public WasapiMicrophoneInput(MMDevice device, AudioRingBuffer[] queues, PeakMeter meter, TimeSpan bufferDuration)
    {
        _device = device;
        _queues = queues;
        _meter = meter;
        _bufferMilliseconds = (int)Math.Round(bufferDuration.TotalMilliseconds);
    }

    public WindowedRange PacketInterval { get; } = new();

    public void Start()
    {
        // WithDevice is essential: without it NAudio falls back to the default microphone.
        var recorder = new WasapiRecorderBuilder()
            .WithDevice(_device)
            .WithSharedMode()
            .WithEventSync()
            .WithBufferLength(_bufferMilliseconds)
            .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount))
            .WithMmcssThreadPriority("Pro Audio")
            .Build();
        try
        {
            recorder.DataAvailable += OnDataAvailable;
            recorder.RecordingStopped += OnRecordingStopped;
            _recorder = recorder;
            Volatile.Write(ref _isCapturing, true);
            recorder.StartRecording();
        }
        catch
        {
            Volatile.Write(ref _isCapturing, false);
            _recorder = null;
            recorder.Dispose();
            throw;
        }
    }

    public MicrophoneStatistics GetStatistics() => new()
    {
        IsCapturing = Volatile.Read(ref _isCapturing),
        Error = Volatile.Read(ref _error),
        Packets = Volatile.Read(ref _packets),
        Discontinuities = Volatile.Read(ref _discontinuities),
        Overruns = Volatile.Read(ref _overruns),
        DroppedFrames = Volatile.Read(ref _droppedFrames),
        MaxPacketIntervalMilliseconds = PacketInterval.Max,
        AudioThreadAllocatedBytes = Volatile.Read(ref _allocatedBytes),
        AudioThreadPriority = Volatile.Read(ref _threadPriority),
    };

    public void Dispose()
    {
        // Joins the capture thread.
        _recorder?.Dispose();
        _recorder = null;
        Volatile.Write(ref _isCapturing, false);
    }

    // Runs on the capture thread for every packet: the real-time rules apply.
    private void OnDataAvailable(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        var samples = MemoryMarshal.Cast<byte, float>(buffer);
        var frames = samples.Length / AudioEngineFormat.ChannelCount;
        if (frames == 0)
        {
            // Some drivers (the Steam virtual microphone, for one) announce a packet and then hand
            // over an empty one, with device position 0. It carries nothing, so it is ignored.
            return;
        }

        var timestamp = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var packet = _packets + 1;

        if (packet == 1)
        {
            Volatile.Write(ref _threadPriority, NativeMethods.GetCurrentThreadPriority());
        }
        else
        {
            PacketInterval.Add((timestamp - _lastTimestamp) * 1000.0 / Stopwatch.Frequency);

            // Windows flags a gap itself; a device position that jumps by well over one packet is a gap
            // too. The margin tolerates positions counted in the device's own rate.
            var advance = devicePosition - _lastDevicePosition;
            if ((flags & AudioClientBufferFlags.DataDiscontinuity) != 0 || advance > (_lastFrames * 3 / 2) + 2)
            {
                Volatile.Write(ref _discontinuities, _discontinuities + 1);
            }
        }

        var dropped = WriteToQueues(samples, _queues);
        if (dropped > 0)
        {
            Volatile.Write(ref _droppedFrames, _droppedFrames + dropped);
            Volatile.Write(ref _overruns, _overruns + 1);
        }

        _meter.Update(Peak(samples), frames);

        if (packet > WarmUpPackets)
        {
            Volatile.Write(ref _allocatedBytes, _allocatedBytes + (allocated - _allocatedAtLastPacket));
        }

        _allocatedAtLastPacket = allocated;
        _lastTimestamp = timestamp;
        _lastDevicePosition = devicePosition;
        _lastFrames = frames;
        Volatile.Write(ref _packets, packet);
    }

    /// <summary>
    /// Writes one packet into the queue of every output that still reads it. Capture thread only.
    /// </summary>
    /// <param name="samples">The packet, interleaved stereo.</param>
    /// <param name="queues">One queue per output.</param>
    /// <returns>The frames that did not fit, added up over the queues: 0 unless a queue was full.</returns>
    internal static int WriteToQueues(ReadOnlySpan<float> samples, AudioRingBuffer[] queues)
    {
        var frames = samples.Length / AudioEngineFormat.ChannelCount;
        var dropped = 0;
        foreach (var queue in queues)
        {
            // The output of a closed queue has stopped (its device went away). Filling the queue
            // would count every packet after that as an overrun, though nobody hears a gap.
            if (!queue.IsReaderClosed)
            {
                dropped += frames - queue.Write(samples);
            }
        }

        return dropped;
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        Volatile.Write(ref _isCapturing, false);
        if (e.Exception is not null)
        {
            // TODO(M1): reopen the microphone when it comes back.
            Volatile.Write(ref _error, e.Exception.Message);
        }
    }

    private static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }
}
