using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

// Source-generated serialization: no reflection, so it is trim- and Native AOT-safe.
// Comments and trailing commas are accepted because people edit this file by hand.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(AudioDeviceChoice[]))]
[JsonSerializable(typeof(VoicePresetSettings[]))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
