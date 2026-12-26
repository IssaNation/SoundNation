using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Settings;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// What <c>voice.json</c> says about a voice in the folder of voices.
/// </summary>
internal sealed record VoiceDocument
{
    public string? Name { get; init; }

    public string? Origin { get; init; }

    public string? License { get; init; }

    public VoiceTuningSettings? Tuning { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}

/// <summary>
/// A preset of Gaming-Voice-Changer, as far as it says something about a voice.
/// </summary>
internal sealed record VoicePresetFile
{
    public string? Label { get; init; }

    public VoicePresetValues? Settings { get; init; }
}

/// <summary>
/// The values of a <see cref="VoicePresetFile"/>. The names in the file are those of RVC.
/// </summary>
internal sealed record VoicePresetValues
{
    [JsonPropertyName("pth_path")]
    public string? Model { get; init; }

    [JsonPropertyName("index_path")]
    public string? Index { get; init; }

    public double? Pitch { get; init; }

    public double? Formant { get; init; }

    [JsonPropertyName("index_rate")]
    public double? IndexRate { get; init; }

    [JsonPropertyName("rms_mix_rate")]
    public double? VolumeRate { get; init; }
}

// Source-generated serialization: no reflection, so it is trim- and Native AOT-safe.
// Comments and trailing commas are accepted because people edit these files by hand.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(VoiceDocument))]
[JsonSerializable(typeof(VoicePresetFile))]
internal sealed partial class VoiceJsonContext : JsonSerializerContext;
