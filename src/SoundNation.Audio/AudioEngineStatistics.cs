namespace SoundNation.Audio;

/// <summary>
/// A snapshot of the engine's counters. Taking one allocates nothing, so it can be polled.
/// </summary>
public readonly record struct AudioEngineStatistics
{
    /// <summary>Gets a value indicating whether the engine was running when the snapshot was taken.</summary>
    public bool IsRunning { get; init; }

    /// <summary>Gets the counters for what you hear.</summary>
    public OutputStatistics Me { get; init; }

    /// <summary>Gets the counters for what others hear.</summary>
    public OutputStatistics Others { get; init; }

    /// <summary>Gets the counters for the microphone capture.</summary>
    public MicrophoneStatistics Microphone { get; init; }

    /// <summary>
    /// Gets the total number of audible glitches: output underruns, microphone queue underruns and
    /// resyncs, capture overruns and capture discontinuities.
    /// </summary>
    /// <remarks>
    /// A microphone queue fault counts only while its output is playing: underruns and resyncs happen
    /// only when the output reads the queue, and once an output has stopped its queue is skipped by
    /// the capture thread, so it cannot overrun. A lost device is reported once, by
    /// <see cref="OutputStatistics.IsPlaying"/> and <see cref="OutputStatistics.Error"/>.
    /// </remarks>
    public long GlitchCount =>
        Me.Underruns + Others.Underruns
        + Me.MicrophoneQueue.Underruns + Others.MicrophoneQueue.Underruns
        + Me.MicrophoneQueue.Resyncs + Others.MicrophoneQueue.Resyncs
        + Microphone.Overruns + Microphone.Discontinuities;
}
