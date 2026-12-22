namespace SoundNation.Audio;

/// <summary>
/// Which device an endpoint uses: one named device or none. There is no "Windows default" choice, and
/// the engine never falls back to another device than the one named here.
/// </summary>
public sealed record EndpointSelection
{
    private EndpointSelection(string? deviceId, string? lastKnownName)
    {
        DeviceId = deviceId;
        LastKnownName = lastKnownName;
    }

    /// <summary>Gets the selection of no device: the endpoint stays off.</summary>
    public static EndpointSelection None { get; } = new(null, null);

    /// <summary>Gets the selected device's <see cref="AudioDeviceInfo.Id"/>, or <see langword="null"/> for none.</summary>
    public string? DeviceId { get; }

    /// <summary>Gets the name to show while the device is absent and Windows no longer knows its name.</summary>
    public string? LastKnownName { get; }

    /// <summary>Gets a value indicating whether no device is selected.</summary>
    public bool IsNone => DeviceId is null;

    /// <summary>Selects a device. It may be absent; the engine opens it when it appears.</summary>
    /// <param name="deviceId">The device's <see cref="AudioDeviceInfo.Id"/>.</param>
    /// <param name="lastKnownName">Its name when it was chosen, or <see langword="null"/>.</param>
    /// <returns>The selection.</returns>
    /// <exception cref="ArgumentException">The ID is empty.</exception>
    public static EndpointSelection Device(string deviceId, string? lastKnownName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return new EndpointSelection(deviceId, lastKnownName);
    }
}
