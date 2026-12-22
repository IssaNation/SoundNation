namespace SoundNation.Audio;

/// <summary>
/// The state of the drift-corrected queue that carries the microphone to one output, which runs on
/// a different clock than the microphone.
/// </summary>
public readonly record struct MicrophoneQueueStatistics
{
    /// <summary>Gets a value indicating whether the queue has filled to its target and audio is flowing.</summary>
    public bool IsRunning { get; init; }

    /// <summary>Gets the level the queue is kept at, in milliseconds.</summary>
    public double TargetMilliseconds { get; init; }

    /// <summary>Gets the queue level smoothed over about a second, in milliseconds.</summary>
    public double LevelMilliseconds { get; init; }

    /// <summary>Gets the lowest level seen when the output read from the queue, in milliseconds, or NaN before the first read.</summary>
    public double MinLevelMilliseconds { get; init; }

    /// <summary>Gets the highest level seen when the output read from the queue, in milliseconds, or NaN before the first read.</summary>
    public double MaxLevelMilliseconds { get; init; }

    /// <summary>Gets the current playback-rate correction in parts per million: positive drains the queue.</summary>
    public double CorrectionPpm { get; init; }

    /// <summary>Gets the number of times the queue ran dry while audio was flowing (each is an audible gap).</summary>
    public long Underruns { get; init; }

    /// <summary>
    /// Gets the number of times audio was dropped while it was flowing, because the queue had grown far past
    /// its target or because the audio was too old to be heard.
    /// </summary>
    public long Resyncs { get; init; }

    /// <summary>Adds the counters of <paramref name="other"/>; everything else stays.</summary>
    internal MicrophoneQueueStatistics Add(in MicrophoneQueueStatistics other, int sign = 1) => this with
    {
        Underruns = Underruns + (sign * other.Underruns),
        Resyncs = Resyncs + (sign * other.Resyncs),
    };
}
