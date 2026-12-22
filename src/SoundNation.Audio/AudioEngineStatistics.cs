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

    /// <summary>Gets the counters for the voice bus.</summary>
    public VoiceBusStatistics VoiceBus { get; init; }

    /// <summary>
    /// Gets the total number of audible glitches: output underruns, microphone queue underruns and
    /// resyncs, capture overruns and discontinuities, and gaps and resyncs of an external voice source.
    /// </summary>
    /// <remarks>
    /// A gap counts when the audio goes on after it. A device that went away, or a voice changer that
    /// stalled, is a state and not a glitch: see <see cref="EndpointStatistics"/> and
    /// <see cref="VoiceBusStatistics.Stalls"/>.
    /// </remarks>
    public long GlitchCount =>
        Me.Underruns + Others.Underruns
        + Me.MicrophoneQueue.Underruns + Others.MicrophoneQueue.Underruns
        + Me.MicrophoneQueue.Resyncs + Others.MicrophoneQueue.Resyncs
        + Microphone.Overruns + Microphone.Discontinuities
        + VoiceBus.Gaps + VoiceBus.Resyncs;
}
