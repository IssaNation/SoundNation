using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// A preset for the voice that the user made, as it is stored.
/// </summary>
public sealed record VoicePresetSettings
{
    /// <summary>Gets what the settings refer to it by.</summary>
    public string? Id { get; init; }

    /// <summary>Gets the name the user gave it.</summary>
    public string? Name { get; init; }

    /// <summary>Gets its values.</summary>
    public VoiceEffectSettings Effects
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
