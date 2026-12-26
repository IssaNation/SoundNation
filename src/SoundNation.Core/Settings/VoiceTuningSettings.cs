using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.Core.Settings;

/// <summary>
/// How a voice of the voice changer is used, as it is stored. <see langword="null"/> means not set.
/// </summary>
public sealed record VoiceTuningSettings
{
    /// <inheritdoc cref="VoiceTuning.Pitch"/>
    public double? Pitch
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceTuning.Formant"/>
    public double? Formant
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceTuning.IndexRate"/>
    public double? IndexRate
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceTuning.VolumeRate"/>
    public double? VolumeRate
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Gets the values to use.
    /// </summary>
    /// <param name="defaults">Those of the voice, for what is not set.</param>
    /// <returns>The values, all within their limits.</returns>
    public VoiceTuning Resolve(VoiceTuning defaults) => new VoiceTuning(
        Pitch ?? defaults.Pitch,
        Formant ?? defaults.Formant,
        IndexRate ?? defaults.IndexRate,
        VolumeRate ?? defaults.VolumeRate).Clamp();

    /// <summary>
    /// Sets all values.
    /// </summary>
    /// <param name="tuning">The values.</param>
    public VoiceTuningSettings With(VoiceTuning tuning) => this with
    {
        Pitch = tuning.Pitch,
        Formant = tuning.Formant,
        IndexRate = tuning.IndexRate,
        VolumeRate = tuning.VolumeRate,
    };
}
