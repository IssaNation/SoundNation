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
        IsSameDevice(Device.DeviceId, other.Device.DeviceId)
        && Buffer == other.Buffer
        && Queue == other.Queue;

    /// <summary>Checks whether <paramref name="other"/> asks for the same. The name to show for the device does not count.</summary>
    public bool AsksTheSameAs(EndpointTarget other) => this with { Device = other.Device } == other && IsSameDevice(Device.DeviceId, other.Device.DeviceId);

    /// <summary>Checks whether the answer to "would these two devices make a loop?" also holds for <paramref name="other"/>.</summary>
    public bool IsSamePairAs(EndpointTarget other) =>
        IsSameDevice(Device.DeviceId, other.Device.DeviceId) && IsSameDevice(OthersId, other.OthersId) && AllowedPair == other.AllowedPair;

    /// <summary>Checks whether these are the microphone and the others output that are wanted now.</summary>
    public bool IsPair(string microphoneId, string othersId) =>
        IsSameDevice(Device.DeviceId, microphoneId) && IsSameDevice(OthersId, othersId);

    private static bool IsSameDevice(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
