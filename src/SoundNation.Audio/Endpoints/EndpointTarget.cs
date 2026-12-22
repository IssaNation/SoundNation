namespace SoundNation.Audio.Endpoints;

/// <summary>
/// What the engine wants from one of its devices.
/// </summary>
/// <param name="Device">The device, or none to keep it closed.</param>
/// <param name="OffReason">Why it is closed when there is no device.</param>
/// <param name="Buffer">The device buffer.</param>
internal sealed record EndpointTarget(EndpointSelection Device, EndpointProblem OffReason, TimeSpan Buffer)
{
    /// <summary>The target of a stopped engine.</summary>
    public static readonly EndpointTarget Off = new(EndpointSelection.None, EndpointProblem.None, TimeSpan.Zero);

    /// <summary>Gets the level of the microphone queues, for the microphone.</summary>
    public TimeSpan Queue { get; init; }

    /// <summary>Gets the selected others output, for the microphone: it must not belong to the same device.</summary>
    public string? OthersId { get; init; }

    /// <summary>Gets the pair of devices that is allowed although they belong together, for the microphone.</summary>
    public DevicePair? AllowedPair { get; init; }

    /// <summary>Checks whether a stream opened for this target also serves <paramref name="other"/>.</summary>
    public bool OpensSameStreamAs(EndpointTarget other) =>
        string.Equals(Device.DeviceId, other.Device.DeviceId, StringComparison.OrdinalIgnoreCase)
        && Buffer == other.Buffer
        && Queue == other.Queue;
}
