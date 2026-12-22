namespace SoundNation.Audio.Endpoints;

/// <summary>
/// What Windows knows about a device, read without opening it.
/// </summary>
/// <param name="Device">Its ID, names, direction and format.</param>
/// <param name="IsActive">Whether it can be opened now, rather than being unplugged, turned off or disabled.</param>
internal sealed record EndpointDescription(AudioDeviceInfo Device, bool IsActive)
{
    /// <summary>Gets a value indicating whether the name is known that <see cref="IsSameDeviceAs"/> goes by.</summary>
    public bool HasDeviceName => !string.IsNullOrWhiteSpace(Device.DeviceName);

    /// <summary>
    /// Checks whether two endpoints belong to the same Windows device, as both ends of a virtual cable do.
    /// </summary>
    /// <remarks>
    /// It compares the names of the devices behind the endpoints. That is a heuristic, since Windows has no
    /// property that ties the ends of a cable together: two identical headsets can share a name, and a
    /// driver may name its two ends differently.
    /// </remarks>
    public bool IsSameDeviceAs(EndpointDescription other) =>
        HasDeviceName && string.Equals(Device.DeviceName, other.Device.DeviceName, StringComparison.OrdinalIgnoreCase);
}
