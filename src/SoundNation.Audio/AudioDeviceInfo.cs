namespace SoundNation.Audio;

/// <summary>
/// An active audio endpoint as Windows reports it.
/// </summary>
/// <param name="Id">The endpoint ID. It stays the same across restarts, so settings store devices by this ID.</param>
/// <param name="Name">The name Windows shows for the endpoint, for example "Headphones (USB Audio)".</param>
/// <param name="Direction">Whether the endpoint plays or records.</param>
/// <param name="SampleRate">The shared-mode sample rate in hertz, or 0 when Windows does not report one.</param>
/// <param name="ChannelCount">The shared-mode channel count, or 0 when Windows does not report one.</param>
public sealed record AudioDeviceInfo(
    string Id,
    string Name,
    AudioDeviceDirection Direction,
    int SampleRate,
    int ChannelCount)
{
    /// <summary>
    /// Gets the name of the device behind the endpoint, for example "USB Audio", or <see langword="null"/>
    /// when Windows does not report one. The endpoints of one device share it, such as a headset's
    /// earphones and microphone or both ends of a virtual cable.
    /// </summary>
    public string? DeviceName { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is the device Windows plays or records with by default. It is
    /// only a suggestion for the user: SoundNation never opens a device because it is the default.
    /// </summary>
    public bool IsDefault { get; init; }

    /// <summary>Gets a value indicating whether this is the device Windows plays or records calls with by default.</summary>
    public bool IsDefaultForCalls { get; init; }
}
