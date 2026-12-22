using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// An audio device the user chose.
/// </summary>
public sealed record AudioDeviceChoice
{
    /// <summary>Gets Windows' ID of the device.</summary>
    public string? DeviceId { get; init; }

    /// <summary>Gets the name the device had when it was last seen, to show while it is unplugged.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
