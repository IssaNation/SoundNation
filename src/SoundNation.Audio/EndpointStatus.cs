namespace SoundNation.Audio;

/// <summary>
/// The state of one of the engine's devices.
/// </summary>
public readonly record struct EndpointStatus
{
    /// <summary>Gets which device this is about.</summary>
    public EndpointRole Role { get; init; }

    /// <summary>Gets what the device is doing.</summary>
    public EndpointState State { get; init; }

    /// <summary>
    /// Gets why it is not running. A device can also run with a problem: a microphone that others cannot hear
    /// yet has <see cref="EndpointProblem.FeedbackUnchecked"/>.
    /// </summary>
    public EndpointProblem Problem { get; init; }

    /// <summary>Gets the Windows error code behind the problem, or 0.</summary>
    public int HResult { get; init; }

    /// <summary>Gets the technical message behind the problem, or <see langword="null"/>.</summary>
    public string? Detail { get; init; }

    /// <summary>Gets the selected device's ID, or <see langword="null"/>.</summary>
    public string? DeviceId { get; init; }

    /// <summary>Gets the device's name; while Windows does not know the device, the last known one.</summary>
    public string? DeviceName { get; init; }

    /// <summary>Gets the sample rate the device itself runs at, which Windows converts to and from; 0 when unknown.</summary>
    public int DeviceSampleRate { get; init; }

    /// <summary>Gets the device's own channel count; 0 when unknown.</summary>
    public int DeviceChannelCount { get; init; }

    /// <summary>Gets a number that goes up with each attempt to open the device.</summary>
    public long Generation { get; init; }

    /// <summary>Gets when the state was entered.</summary>
    public DateTimeOffset Since { get; init; }

    /// <summary>Gets when the engine tries the device, or the check it failed, again by itself, if it does.</summary>
    public DateTimeOffset? NextRetryAt { get; init; }
}
