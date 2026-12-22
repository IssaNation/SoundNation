namespace SoundNation.Audio;

/// <summary>
/// Counters for the voice bus, since the engine started or since <see cref="IAudioEngine.ResetStatistics"/>.
/// Blocks are 10 ms long; the block counters move only with <see cref="VoiceSource.External"/>.
/// </summary>
public readonly record struct VoiceBusStatistics
{
    /// <summary>Gets what feeds the bus.</summary>
    public VoiceSource Source { get; init; }

    /// <summary>Gets what the bus is doing.</summary>
    public VoiceBusState State { get; init; }

    /// <summary>Gets the current session's number.</summary>
    public uint Session { get; init; }

    /// <summary>Gets the last health the transport reported.</summary>
    public ExternalSourceHealth Health { get; init; }

    /// <summary>Gets the detail the transport gave with its health, or <see langword="null"/>.</summary>
    public string? HealthDetail { get; init; }

    /// <summary>Gets the number of microphone blocks handed to the transport.</summary>
    public long BlocksSubmitted { get; init; }

    /// <summary>Gets the number of microphone blocks dropped because the transport did not read them.</summary>
    public long InputBlocksDropped { get; init; }

    /// <summary>Gets the number of the transport's blocks that were played.</summary>
    public long BlocksPlayed { get; init; }

    /// <summary>Gets the number of blocks that came after their time and were dropped.</summary>
    public long LateBlocks { get; init; }

    /// <summary>Gets the number of blocks dropped because they belong to an older session, or came before their session's start.</summary>
    public long StaleBlocks { get; init; }

    /// <summary>Gets the number of 10 ms stretches with no block to play.</summary>
    public long MissingBlocks { get; init; }

    /// <summary>Gets the number of gaps after which the audio went on in the same session. Each is a glitch.</summary>
    public long Gaps { get; init; }

    /// <summary>Gets the number of times the transport delivered nothing for 100 ms. A stall is reported as an event, not as a glitch.</summary>
    public long Stalls { get; init; }

    /// <summary>
    /// Gets the number of times audio was dropped to get back to the normal delay: blocks had piled up, or
    /// what was next to play had become too old. Each is a glitch.
    /// </summary>
    public long Resyncs { get; init; }

    /// <summary>Gets the time from recording a block to queueing its changed version for the outputs, in milliseconds, or NaN.</summary>
    public double LatencyMilliseconds { get; init; }

    internal VoiceBusStatistics Add(in VoiceBusStatistics other, int sign = 1) => this with
    {
        BlocksSubmitted = BlocksSubmitted + (sign * other.BlocksSubmitted),
        InputBlocksDropped = InputBlocksDropped + (sign * other.InputBlocksDropped),
        BlocksPlayed = BlocksPlayed + (sign * other.BlocksPlayed),
        LateBlocks = LateBlocks + (sign * other.LateBlocks),
        StaleBlocks = StaleBlocks + (sign * other.StaleBlocks),
        MissingBlocks = MissingBlocks + (sign * other.MissingBlocks),
        Gaps = Gaps + (sign * other.Gaps),
        Stalls = Stalls + (sign * other.Stalls),
        Resyncs = Resyncs + (sign * other.Resyncs),
    };
}
