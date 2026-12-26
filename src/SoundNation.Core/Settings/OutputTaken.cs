using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Outputs;

namespace SoundNation.Core.Settings;

/// <summary>
/// That SoundNation has switched Windows to another device, and which one it was before. With it the user can stop using a device without
/// choosing another one.
/// </summary>
/// <remarks>It counts only while Windows still plays to <see cref="To"/>: otherwise somebody has chosen another output since.</remarks>
public sealed record OutputTaken
{
    /// <summary>Gets the device Windows played to before SoundNation switched, however often it has switched since.</summary>
    public AudioDeviceChoice? Before { get; init; }

    /// <summary>Gets the ID of the device SoundNation switched to last.</summary>
    public string? To { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Finds what to note after a switch.
    /// </summary>
    /// <param name="noted">What was noted before it.</param>
    /// <param name="from">The device Windows played to until then, or <see langword="null"/> for none.</param>
    /// <param name="to">The ID of the device it plays to now.</param>
    /// <returns>The note, or <see langword="null"/> if there is nothing to go back to.</returns>
    public static OutputTaken? After(OutputTaken? noted, AudioDeviceChoice? from, string to)
    {
        ArgumentNullException.ThrowIfNull(to);

        // From one device to the next, the first one stays the one to go back to.
        var before = noted?.GetBefore(from?.DeviceId) ?? from;
        return string.IsNullOrEmpty(before?.DeviceId) || OutputSwitch.IsSame(before.DeviceId, to) ? null : new() { Before = before, To = to };
    }

    /// <summary>
    /// Gets the device to go back to.
    /// </summary>
    /// <param name="current">The ID of the device Windows plays to now.</param>
    /// <returns>The device, or <see langword="null"/> if SoundNation has not switched to the present one.</returns>
    public AudioDeviceChoice? GetBefore(string? current) =>
        !string.IsNullOrEmpty(current) && OutputSwitch.IsSame(To, current) && !string.IsNullOrEmpty(Before?.DeviceId) && !OutputSwitch.IsSame(Before.DeviceId, current)
            ? Before
            : null;
}
