namespace SoundNation.Audio;

/// <summary>
/// The devices an <see cref="IAudioEngine"/> uses, by <see cref="AudioDeviceInfo.Id"/>, and its buffer sizes.
/// </summary>
public sealed record AudioEngineOptions
{
    /// <summary>
    /// The output buffer duration used unless another is given: 40 ms. NAudio's own default of
    /// 200 ms is far too long for a soundboard. Devices that should ask every 10 ms sometimes ask
    /// only every 20 ms (virtual devices often do), and .NET garbage collections pause the audio
    /// threads for up to about 10 ms under heavy load; 40 ms leaves 20 ms of headroom over the
    /// first, and measured about 70 ms write-to-endpoint latency.
    /// </summary>
    public static readonly TimeSpan DefaultBufferDuration = TimeSpan.FromMilliseconds(40);

    /// <summary>
    /// The microphone queue level used unless another is given: 50 ms. The queue must hold one
    /// output request plus one microphone packet plus their timing jitter. With an output that
    /// asks for 20 ms at a time, 30 ms ran dry twice in ten minutes; 50 ms keeps about 10 ms spare.
    /// </summary>
    public static readonly TimeSpan DefaultMicrophoneQueueDuration = TimeSpan.FromMilliseconds(50);

    /// <summary>The shortest accepted <see cref="BufferDuration"/>.</summary>
    public static readonly TimeSpan MinBufferDuration = TimeSpan.FromMilliseconds(10);

    /// <summary>The longest accepted <see cref="BufferDuration"/>.</summary>
    public static readonly TimeSpan MaxBufferDuration = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The shortest accepted <see cref="MicrophoneQueueDuration"/>: 25 ms. A queue must hold more than
    /// one output request (the device period, 10 ms on most devices) plus one microphone packet and
    /// their jitter, or it runs dry again and again. In simulation with clocks 500 ppm apart, 20 ms
    /// ran dry about once a second against a 10 ms device and 25 ms never did.
    /// </summary>
    public static readonly TimeSpan MinMicrophoneQueueDuration = TimeSpan.FromMilliseconds(25);

    /// <summary>The longest accepted <see cref="MicrophoneQueueDuration"/>.</summary>
    public static readonly TimeSpan MaxMicrophoneQueueDuration = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Gets the render endpoint for what others hear, normally the input side of a virtual cable.
    /// </summary>
    public required string OthersDeviceId { get; init; }

    /// <summary>
    /// Gets the render endpoint for what you hear, normally your headphones.
    /// </summary>
    public required string MeDeviceId { get; init; }

    /// <summary>
    /// Gets the capture endpoint passed through to others, or <see langword="null"/> for no microphone.
    /// </summary>
    public string? MicrophoneDeviceId { get; init; }

    /// <summary>
    /// Gets the WASAPI buffer duration for each output device: roughly the output latency. Larger
    /// buffers survive longer stalls (for example garbage-collection pauses) without a glitch.
    /// </summary>
    public TimeSpan BufferDuration { get; init; } = DefaultBufferDuration;

    /// <summary>
    /// Gets the level the microphone queue is kept at between the microphone and each output. It
    /// absorbs the two devices' timing jitter and adds this much delay to the microphone.
    /// </summary>
    /// <remarks>
    /// It must be longer than the output's device period plus one microphone packet. A device that
    /// asks every 20 ms (some virtual ones do) needs about 40 ms; the default suits both.
    /// </remarks>
    public TimeSpan MicrophoneQueueDuration { get; init; } = DefaultMicrophoneQueueDuration;

    /// <summary>
    /// Checks that every value is in range.
    /// </summary>
    /// <exception cref="ArgumentException">A device ID is empty or a duration is out of range.</exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(MeDeviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(OthersDeviceId);
        if (MicrophoneDeviceId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(MicrophoneDeviceId);
        }

        if (BufferDuration < MinBufferDuration || BufferDuration > MaxBufferDuration)
        {
            throw new ArgumentException(
                $"The buffer duration must be between {MinBufferDuration.TotalMilliseconds} and {MaxBufferDuration.TotalMilliseconds} ms.");
        }

        if (MicrophoneQueueDuration < MinMicrophoneQueueDuration || MicrophoneQueueDuration > MaxMicrophoneQueueDuration)
        {
            throw new ArgumentException(
                $"The microphone queue duration must be between {MinMicrophoneQueueDuration.TotalMilliseconds} and {MaxMicrophoneQueueDuration.TotalMilliseconds} ms.");
        }
    }
}
