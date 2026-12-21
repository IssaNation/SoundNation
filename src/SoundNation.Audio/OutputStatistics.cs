namespace SoundNation.Audio;

/// <summary>
/// Counters and timings for one output device, for diagnostics and the glitch count.
/// </summary>
/// <remarks>
/// Minimum and maximum values cover the time since the engine started or since the last
/// <see cref="IAudioEngine.ResetMinMaxStatistics"/>. Milliseconds are NaN until measured.
/// </remarks>
public readonly record struct OutputStatistics
{
    /// <summary>Gets a value indicating whether the device stream is running.</summary>
    public bool IsPlaying { get; init; }

    /// <summary>Gets why the stream stopped on its own, such as a device that was unplugged, or <see langword="null"/>.</summary>
    public string? Error { get; init; }

    /// <summary>Gets the size of the device buffer Windows granted, in milliseconds: the main part of the output latency.</summary>
    public double BufferMilliseconds { get; init; }

    /// <summary>Gets the device period: how often Windows asks for more audio, in milliseconds.</summary>
    public double PeriodMilliseconds { get; init; }

    /// <summary>Gets the number of times the device asked for audio.</summary>
    public long Callbacks { get; init; }

    /// <summary>
    /// Gets the number of times the device buffer had run empty when it asked for more. Each one is an
    /// audible gap; this is the main glitch counter. The first few requests after the stream starts are
    /// not counted, because some devices take the whole first buffer at once.
    /// </summary>
    public long Underruns { get; init; }

    /// <summary>
    /// Gets the number of requests that came more than one and a half device periods after the one before.
    /// A late request is not a glitch by itself (virtual devices often signal irregularly); it is one
    /// when it also shows up as an underrun.
    /// </summary>
    public long LateCallbacks { get; init; }

    /// <summary>Gets the longest time between two requests, in milliseconds.</summary>
    public double MaxCallbackIntervalMilliseconds { get; init; }

    /// <summary>
    /// Gets the least audio left in the device buffer when it asked for more, in milliseconds. It shows
    /// how close the output came to an underrun: zero means it ran empty.
    /// </summary>
    public double MinHeadroomMilliseconds { get; init; }

    /// <summary>
    /// Gets the latest write-to-endpoint latency in milliseconds: how long a sample written now waits
    /// before it reaches the device, from the device clock.
    /// </summary>
    public double LatencyMilliseconds { get; init; }

    /// <summary>Gets the lowest write-to-endpoint latency, in milliseconds.</summary>
    public double MinLatencyMilliseconds { get; init; }

    /// <summary>Gets the highest write-to-endpoint latency, in milliseconds.</summary>
    public double MaxLatencyMilliseconds { get; init; }

    /// <summary>Gets the number of sounds playing on this output.</summary>
    public int ActiveVoices { get; init; }

    /// <summary>Gets the number of sounds not started because every voice was busy.</summary>
    public long VoicesRejected { get; init; }

    /// <summary>Gets the number of commands lost because the output's command queue was full.</summary>
    public long CommandsDropped { get; init; }

    /// <summary>Gets the limiter's gain on the last sample: 1 when it is not limiting.</summary>
    public float LimiterGain { get; init; }

    /// <summary>
    /// Gets the bytes of memory allocated on the output's audio thread after its first callbacks. The
    /// real-time rules require this to stay at zero.
    /// </summary>
    public long AudioThreadAllocatedBytes { get; init; }

    /// <summary>
    /// Gets the audio thread's Windows priority as GetThreadPriority reports it, or <see cref="int.MinValue"/>
    /// before the first callback. MMCSS "Pro Audio" raises it above the normal range (above 2).
    /// </summary>
    public int AudioThreadPriority { get; init; }

    /// <summary>Gets the state of the microphone queue feeding this output.</summary>
    public MicrophoneQueueStatistics MicrophoneQueue { get; init; }
}
