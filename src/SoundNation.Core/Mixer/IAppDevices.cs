namespace SoundNation.Core.Mixer;

/// <summary>
/// The device that Windows has for single programs, as its own volume mixer sets it. Windows keeps one for each program file, for all of its
/// processes and for later.
/// </summary>
/// <remarks>It belongs to the mixer's thread, and to the <see cref="ISessionSource"/> it comes from.</remarks>
public interface IAppDevices
{
    /// <summary>
    /// Reads the device that is chosen for a program, also while that one is not connected.
    /// </summary>
    /// <param name="processId">One of its processes, which has or had sound.</param>
    /// <param name="program">Its file.</param>
    /// <param name="role">For which kind of sound.</param>
    /// <returns>The device's ID, nothing (<c>""</c>) for Windows' default, or <see langword="null"/> if Windows does not say.</returns>
    string? ReadDevice(uint processId, string program, AppDeviceRole role);

    /// <summary>
    /// Chooses the device for a program. What it plays moves there at once, unless it has chosen a device itself.
    /// </summary>
    /// <param name="processId">One of its processes, which has or had sound.</param>
    /// <param name="program">Its file.</param>
    /// <param name="role">For which kind of sound.</param>
    /// <param name="deviceId">The device's ID, or <c>""</c> for Windows' default.</param>
    /// <returns>Whether Windows took it. It takes no device that is not connected.</returns>
    bool SetDevice(uint processId, string program, AppDeviceRole role, string deviceId);

    /// <summary>Tells whether an app may be sent to a device: it is connected, plays, and does not feed a microphone.</summary>
    /// <param name="deviceId">The device's ID.</param>
    bool CanPlayOn(string deviceId);

    /// <summary>Tells whether a device is Windows' default for any kind of sound.</summary>
    /// <param name="deviceId">The device's ID.</param>
    bool IsDefault(string deviceId);

    /// <summary>Finds the name of a device, also while it is not connected.</summary>
    /// <param name="deviceId">The device's ID.</param>
    /// <returns>The name, or <see langword="null"/> if Windows does not know it any more.</returns>
    string? FindName(string deviceId);
}

/// <summary>The kinds of sound for which Windows has a device each. The numbers are its own.</summary>
public enum AppDeviceRole
{
    /// <summary>Games and signals.</summary>
    Console,

    /// <summary>Music and videos.</summary>
    Multimedia,

    /// <summary>Voice chat.</summary>
    Communications,
}
