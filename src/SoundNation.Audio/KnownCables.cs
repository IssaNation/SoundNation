using System.Text.RegularExpressions;

namespace SoundNation.Audio;

/// <summary>
/// The virtual cables SoundNation knows, by the name their driver reports. A headset looks to Windows exactly
/// like a cable, with a playback and a recording end under one device name, so nothing but a list can tell them apart.
/// </summary>
/// <remarks>
/// It goes by <see cref="AudioDeviceInfo.DeviceName"/>, which comes from the driver. The name of an endpoint
/// can be changed by the user in Windows, so it proves nothing.
/// </remarks>
public static partial class KnownCables
{
    // Cables whose recording end holds only what programs play into the cable. Recording from one can never
    // reach a real microphone by itself. Add only products for which that is certain.
    private static readonly string[] PlainCables =
    [
        "VB-Audio Virtual Cable",
        "VB-Audio Cable A",
        "VB-Audio Cable B",
        "VB-Audio Cable C",
        "VB-Audio Cable D",
        "VB-Audio Hi-Fi Cable",
    ];

    // A mixer that behaves like a cable. What its recording ends hold depends on its own settings and is often
    // the user's real microphone.
    private const string MixerPrefix = "VB-Audio VoiceMeeter";

    // Its other end is the microphone that Steam gives to games while streaming. It is no cable for the user.
    private const string SteamMicrophone = "Steam Streaming Microphone";

    /// <summary>
    /// Checks whether a device belongs to a known virtual cable, or to a mixer program that acts as one.
    /// </summary>
    /// <param name="device">Either end.</param>
    public static bool IsCable(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return IsPlainCable(device) || ProductOf(device).StartsWith(MixerPrefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks whether a device belongs to a known cable whose recording end holds only what was played into the
    /// cable, so that recording from it records no microphone.
    /// </summary>
    /// <param name="device">Either end.</param>
    public static bool IsPlainCable(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return PlainCables.Contains(ProductOf(device), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks whether what programs play on a device comes out of a microphone, so that it is probably somebody's voice.
    /// </summary>
    /// <param name="device">A playback device.</param>
    public static bool FeedsMicrophone(AudioDeviceInfo device) =>
        IsCable(device) || string.Equals(ProductOf(device), SteamMicrophone, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Suggests which device others should hear: the playback end of a known cable, simple cables first.
    /// </summary>
    /// <param name="devices">The PC's devices.</param>
    /// <returns>The device, or <see langword="null"/> if there is no known cable.</returns>
    public static AudioDeviceInfo? FindPlaybackEnd(IEnumerable<AudioDeviceInfo> devices)
    {
        // VB-CABLE has a second playback end for 16 channels, "CABLE In 16ch". Either works, but the guides
        // on the web all speak of "CABLE Input".
        return devices
            .Where(device => device.Direction == AudioDeviceDirection.Render && IsCable(device))
            .OrderBy(device => IsPlainCable(device) ? 0 : 1)
            .ThenBy(device => device.Name.Contains("Input", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault();
    }

    /// <summary>
    /// Finds the recording end of a cable: what other programs have to use as their microphone, and the only
    /// device that may be recorded from without asking the user.
    /// </summary>
    /// <param name="playbackEnd">The device others hear.</param>
    /// <param name="devices">The PC's devices.</param>
    /// <returns>
    /// The recording end, or <see langword="null"/> unless the device is a known plain cable with exactly one.
    /// </returns>
    public static AudioDeviceInfo? FindRecordingEnd(AudioDeviceInfo playbackEnd, IEnumerable<AudioDeviceInfo> devices)
    {
        ArgumentNullException.ThrowIfNull(playbackEnd);
        ArgumentNullException.ThrowIfNull(devices);

        if (!IsPlainCable(playbackEnd))
        {
            return null;
        }

        var ends = devices.Where(device => device.Direction == AudioDeviceDirection.Capture && IsSameDevice(device, playbackEnd)).Take(2).ToList();
        return ends.Count == 1 ? ends[0] : null;
    }

    /// <summary>
    /// Checks whether two endpoints have the same device behind them, as far as Windows can say: they share its name.
    /// </summary>
    /// <param name="first">An endpoint.</param>
    /// <param name="second">Another endpoint.</param>
    public static bool IsSameDevice(AudioDeviceInfo first, AudioDeviceInfo second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return !string.IsNullOrWhiteSpace(first.DeviceName) && string.Equals(first.DeviceName, second.DeviceName, StringComparison.OrdinalIgnoreCase);
    }

    // Windows puts a number before the name of a device that was installed again, as in "2- USB Audio".
    private static string ProductOf(AudioDeviceInfo device) => InstallNumber().Replace(device.DeviceName ?? "", "").Trim();

    [GeneratedRegex(@"^\s*\d+-\s+", RegexOptions.CultureInvariant)]
    private static partial Regex InstallNumber();
}
