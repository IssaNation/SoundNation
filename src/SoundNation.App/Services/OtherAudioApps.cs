using SoundNation.Audio;
using SoundNation.Core.Localization;

namespace SoundNation.App.Services;

/// <summary>
/// Other programs that also choose the device Windows plays to, known by the names of their devices alone.
/// </summary>
/// <remarks>
/// Only those whose makers or users say that they do. NVIDIA Broadcast and Voicemeeter leave the choice to the user, and
/// Voicemod asks Windows never to choose its device.
/// </remarks>
internal static class OtherAudioApps
{
    // What is in the names of the devices, whose devices they are, and what chooses the output.
    private static readonly (string Mark, string Maker, string Program)[] Known =
    [
        // "Why is all my audio coming through Sonar - Game?", support.steelseries.com
        ("SteelSeries Sonar", "SteelSeries Sonar", "Sonar"),

        // "Lock default output device", in the overview of Wave Link 3.0, elgato.com
        ("Wave Link", "Elgato Wave Link", "Wave Link"),

        // "Synapse 4 keeps changing default audio device", insider.razer.com
        ("Razer", "Razer", "Razer Synapse"),

        // "How Playback/Output Device Works When Using FxSound", forum.fxsound.com
        ("FxSound", "FxSound", "FxSound"),
    ];

    /// <summary>
    /// Says which of them have devices here.
    /// </summary>
    /// <param name="devices">The connected devices that play.</param>
    /// <returns>A line for each, or <see langword="null"/> if there is none.</returns>
    public static string? Describe(IEnumerable<AudioDeviceInfo> devices)
    {
        var names = devices.Select(device => device.Name).ToList();
        var notes = Known
            .Where(app => names.Exists(name => name.Contains(app.Mark, StringComparison.OrdinalIgnoreCase)))
            .Select(app => Texts.Outputs_OtherApp.With(app.Maker, app.Program))
            .ToList();
        return notes.Count == 0 ? null : string.Join('\n', notes);
    }
}
