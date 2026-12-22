using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio;

/// <summary>
/// What an <see cref="IAudioEngine"/> runs with: its devices, the source of the voice, and its buffer sizes.
/// </summary>
public sealed record AudioEngineConfiguration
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
    /// Gets the playback device for what you hear, normally your headphones. If it is the same device as
    /// <see cref="Others"/>, it stays closed (<see cref="EndpointProblem.SameAsOthers"/>): others would hear
    /// everything that is meant for you alone, and every sound twice.
    /// </summary>
    public EndpointSelection Me { get; init; } = EndpointSelection.None;

    /// <summary>Gets the playback device for what others hear, normally the input side of a virtual cable.</summary>
    public EndpointSelection Others { get; init; } = EndpointSelection.None;

    /// <summary>Gets the recording device for your voice.</summary>
    public EndpointSelection Microphone { get; init; } = EndpointSelection.None;

    /// <summary>Gets what feeds the voice bus.</summary>
    public VoiceSource VoiceSource { get; init; } = VoiceSource.Microphone;

    /// <summary>
    /// Gets a microphone and an others output that may be used together although they belong to the same
    /// Windows device, or <see langword="null"/>. Without it such a microphone is refused
    /// (<see cref="EndpointProblem.FeedbackLoop"/>), because it is usually the far end of the cable that
    /// others hear. The check compares device names, so it can also hit a headset that is both; this
    /// is the way to allow that.
    /// </summary>
    public DevicePair? AllowMicrophoneFromOthersDevice { get; init; }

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
    /// Checks that every value is in range. Whether the devices exist is not checked: a missing one is
    /// not an error, the engine waits for it.
    /// </summary>
    /// <exception cref="ArgumentException">A selection is missing, or a value is out of range.</exception>
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Me);
        ArgumentNullException.ThrowIfNull(Others);
        ArgumentNullException.ThrowIfNull(Microphone);
        if (!Enum.IsDefined(VoiceSource))
        {
            throw new ArgumentException($"Unknown voice source {VoiceSource}.");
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

    /// <summary>
    /// Gets a value indicating whether me and others are the same endpoint. Two endpoints of one device, such
    /// as its speakers and its headphone socket, are not.
    /// </summary>
    internal bool IsMeSameAsOthers => !Me.IsNone && EndpointTarget.IsSameDevice(Me.DeviceId, Others.DeviceId);

    internal EndpointSelection For(EndpointRole role) => role switch
    {
        EndpointRole.Me => Me,
        EndpointRole.Others => Others,
        _ => Microphone,
    };

    internal AudioEngineConfiguration With(EndpointRole role, EndpointSelection selection) => role switch
    {
        EndpointRole.Me => this with { Me = selection },
        EndpointRole.Others => this with { Others = selection },
        _ => this with { Microphone = selection },
    };
}
