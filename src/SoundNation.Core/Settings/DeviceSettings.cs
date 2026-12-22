using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// What the user chose for one audio device, in the settings file.
/// </summary>
public sealed record DeviceSettings
{
    /// <summary>Gets the user's own name for it, or <see langword="null"/>. Windows does not know it.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
