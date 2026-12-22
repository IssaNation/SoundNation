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

    /// <summary>Gets why the device must not be opened although it is selected, or <see cref="EndpointProblem.None"/>.</summary>
    public EndpointProblem Refusal { get; init; }

    /// <summary>Gets the level of the microphone queues, for the microphone.</summary>
    public TimeSpan Queue { get; init; }

    /// <summary>Gets the selected others output, for the microphone: it must not belong to the same device.</summary>
    public string? OthersId { get; init; }

    /// <summary>Gets the pair of devices that is allowed although they belong together, for the microphone.</summary>
    public DevicePair? AllowedPair { get; init; }

    /// <summary>Gets a value indicating whether there is a microphone and an others output to check against each other.</summary>
    public bool HasPair => Device.DeviceId is not null && OthersId is not null;

    /// <summary>Checks whether a stream opened for this target also serves <paramref name="other"/>.</summary>
    public bool OpensSameStreamAs(EndpointTarget other) =>
        IsSameDevice(Device.DeviceId, other.Device.DeviceId)
        && Buffer == other.Buffer
        && Queue == other.Queue
        && Refusal == other.Refusal;

    /// <summary>
    /// Checks whether <paramref name="other"/> asks for the same device in the same way. The name to show for
    /// it does not count, nor does the others output: see <see cref="IsSamePairAs"/>.
    /// </summary>
    public bool AsksTheSameAs(EndpointTarget other) => OpensSameStreamAs(other) && OffReason == other.OffReason;

    /// <summary>Checks whether the answer to "would these two devices make a loop?" also holds for <paramref name="other"/>.</summary>
    public bool IsSamePairAs(EndpointTarget other) =>
        IsSameDevice(Device.DeviceId, other.Device.DeviceId) && IsSameDevice(OthersId, other.OthersId) && AllowedPair == other.AllowedPair;

    /// <summary>Checks whether these are the microphone and the others output that are wanted now.</summary>
    public bool IsPair(string microphoneId, string othersId) =>
        IsSameDevice(Device.DeviceId, microphoneId) && IsSameDevice(OthersId, othersId);

    /// <summary>Compares two device IDs.</summary>
    public static bool IsSameDevice(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
