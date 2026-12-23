namespace SoundNation.Audio;

/// <summary>
/// Counters for the microphone capture stream.
/// </summary>
/// <remarks>
/// Counters cover the time since the engine started or since <see cref="IAudioEngine.ResetStatistics"/>,
/// however often the microphone was reopened. Maximum values cover the current stream, since the last
/// <see cref="IAudioEngine.ResetMinMaxStatistics"/>.
/// </remarks>
public readonly record struct MicrophoneStatistics
{
    /// <summary>Gets a value indicating whether the microphone is being captured.</summary>
    public bool IsCapturing { get; init; }

    /// <summary>Gets the device's state, and how often it was opened and lost.</summary>
    public EndpointStatistics Endpoint { get; init; }

    /// <summary>Gets the number of audio packets received from the device; empty ones are ignored.</summary>
    public long Packets { get; init; }

    /// <summary>
    /// Gets the number of gaps in the captured stream: packets Windows flagged as following a gap
    /// (AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY). Each is a glitch in what others hear.
    /// </summary>
    public long Discontinuities { get; init; }

    /// <summary>
    /// Gets the number of packets whose device position advanced by well over one packet. A
    /// diagnostic, not part of <see cref="AudioEngineStatistics.GlitchCount"/>: it may be a gap Windows
    /// did not flag, or only a device that counts positions in its own rate. Positions Windows flags
    /// as invalid (AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) are left out.
    /// </summary>
    public long PositionJumps { get; init; }

    /// <summary>
    /// Gets the number of packets that did not fit into an output's queue (overruns). The queue of an
    /// output that has stopped, such as a headset that was unplugged, is no longer written or counted.
    /// </summary>
    public long Overruns { get; init; }

    /// <summary>Gets the number of frames lost to overruns.</summary>
    public long DroppedFrames { get; init; }

    /// <summary>Gets the longest time between two packets, in milliseconds, or NaN before the second packet.</summary>
    public double MaxPacketIntervalMilliseconds { get; init; }

    /// <summary>Gets the bytes allocated on the capture thread after its first packets; the real-time rules require zero.</summary>
    public long AudioThreadAllocatedBytes { get; init; }

    /// <summary>Gets the longest time the voice effects took for one packet, in milliseconds, or NaN if they did not run.</summary>
    public double MaxEffectsMilliseconds { get; init; }

    /// <summary>Gets the capture thread's Windows priority, or <see cref="int.MinValue"/> before the first packet.</summary>
    public int AudioThreadPriority { get; init; }

    /// <summary>The statistics of a microphone without a stream.</summary>
    internal static readonly MicrophoneStatistics Closed = new()
    {
        MaxPacketIntervalMilliseconds = double.NaN,
        MaxEffectsMilliseconds = double.NaN,
        AudioThreadPriority = int.MinValue,
    };

    /// <summary>Adds the counters of <paramref name="other"/>; everything else stays.</summary>
    internal MicrophoneStatistics Add(in MicrophoneStatistics other, int sign = 1) => this with
    {
        Endpoint = Endpoint.Add(other.Endpoint, sign),
        Packets = Packets + (sign * other.Packets),
        Discontinuities = Discontinuities + (sign * other.Discontinuities),
        PositionJumps = PositionJumps + (sign * other.PositionJumps),
        Overruns = Overruns + (sign * other.Overruns),
        DroppedFrames = DroppedFrames + (sign * other.DroppedFrames),
        AudioThreadAllocatedBytes = AudioThreadAllocatedBytes + (sign * other.AudioThreadAllocatedBytes),
    };
}
