using NAudio.CoreAudioApi;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceInput;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// One opening of the microphone: the device, on its own clock and audio thread, and the voice bus it feeds.
/// </summary>
internal sealed class MicrophoneStream : IEndpointStream, ICaptureCallback
{
    private const int WarmUpPackets = 8;

    private readonly ICaptureDevice _device;
    private readonly PeakMeter _meter;
    private readonly Action<Exception?> _onStopped;
    private readonly TimeProvider _time;
    private readonly CaptureContinuity _continuity = new();
    private readonly WindowedRange _packetInterval = new();

    // Written only by the capture thread.
    private long _packets;
    private long _overruns;
    private long _droppedFrames;
    private long _lastTimestamp;
    private long _allocatedBytes;
    private int _threadPriority = int.MinValue;

    private bool _stopped;
    private bool _attached;
    private bool _disposing;

    public MicrophoneStream(
        EndpointDescription description,
        ICaptureDevice device,
        VoiceBus voiceBus,
        PeakMeter meter,
        Action<Exception?> onStopped,
        TimeProvider time)
    {
        Description = description;
        _device = device;
        VoiceBus = voiceBus;
        _meter = meter;
        _onStopped = onStopped;
        _time = time;
    }

    /// <inheritdoc/>
    public EndpointDescription Description { get; }

    public VoiceBus VoiceBus { get; }

    public bool IsCapturing => !Volatile.Read(ref _stopped);

    public void Start() => _device.Start(this);

    /// <summary>
    /// Puts the packets to use. Until then they are ignored: only the microphone that is wanted now may
    /// reach the voice changer.
    /// </summary>
    public void Attach() => Volatile.Write(ref _attached, true);

    /// <summary>Ignores every further packet, also those of a thread that will not end.</summary>
    public void Detach() => Volatile.Write(ref _attached, false);

    /// <inheritdoc/>
    public void OnPacket(ReadOnlySpan<float> interleaved, AudioClientBufferFlags flags, long devicePosition, long captureTime)
    {
        var frames = interleaved.Length / AudioEngineFormat.ChannelCount;
        if (frames == 0 || !Volatile.Read(ref _attached))
        {
            // Some drivers (the Steam virtual microphone, for one) announce a packet and then hand
            // over an empty one, with device position 0. It carries nothing, so it is ignored.
            return;
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var timestamp = _time.GetTimestamp();
        var packet = _packets + 1;
        if (packet == 1)
        {
            Volatile.Write(ref _threadPriority, NativeMethods.GetCurrentThreadPriority());
        }
        else
        {
            _packetInterval.Add((timestamp - _lastTimestamp) * 1000.0 / _time.TimestampFrequency);
        }

        _continuity.OnPacket(flags, devicePosition, frames);
        _meter.Update(PeakMeter.PeakOf(interleaved), frames);

        var dropped = VoiceBus.Process(interleaved, captureTime, (flags & AudioClientBufferFlags.TimestampError) == 0);
        if (dropped > 0)
        {
            Volatile.Write(ref _droppedFrames, _droppedFrames + dropped);
            Volatile.Write(ref _overruns, _overruns + 1);
        }

        // Only our own code is measured. NAudio allocates once itself, when the first packet that
        // Windows marks as silent makes it create a buffer of zeros.
        if (packet > WarmUpPackets)
        {
            Volatile.Write(ref _allocatedBytes, _allocatedBytes + GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
        }

        _lastTimestamp = timestamp;
        Volatile.Write(ref _packets, packet);
    }

    /// <inheritdoc/>
    public void OnStopped(Exception? exception)
    {
        Volatile.Write(ref _stopped, true);
        if (!Volatile.Read(ref _disposing))
        {
            _onStopped(exception);
        }
    }

    public MicrophoneStatistics GetStatistics() => new()
    {
        IsCapturing = IsCapturing,
        Packets = Volatile.Read(ref _packets),
        Discontinuities = _continuity.Discontinuities,
        PositionJumps = _continuity.PositionJumps,
        Overruns = Volatile.Read(ref _overruns),
        DroppedFrames = Volatile.Read(ref _droppedFrames),
        MaxPacketIntervalMilliseconds = _packetInterval.Max,
        AudioThreadAllocatedBytes = Volatile.Read(ref _allocatedBytes),
        MaxEffectsMilliseconds = VoiceBus.MaxEffectsMilliseconds,
        AudioThreadPriority = Volatile.Read(ref _threadPriority),
    };

    public void ResetWindows()
    {
        _packetInterval.RequestReset();
        VoiceBus.ResetWindows();
    }

    /// <summary>Closes the device. Blocks until its audio thread has ended.</summary>
    public void Dispose()
    {
        Volatile.Write(ref _disposing, true);
        Detach();
        _device.Dispose();
        Volatile.Write(ref _stopped, true);
    }
}
