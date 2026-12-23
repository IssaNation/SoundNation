using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Voice;

namespace SoundNation.Core.Settings;

/// <summary>
/// The values of the effects on the user's voice, as they are stored. <see langword="null"/> means not set.
/// </summary>
public sealed record VoiceEffectSettings
{
    /// <inheritdoc cref="VoiceEffects.Gain"/>
    public double? Gain
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.LowCut"/>
    public bool? LowCut { get; init; }

    /// <inheritdoc cref="VoiceEffects.NoiseSuppression"/>
    public bool? NoiseSuppression { get; init; }

    /// <inheritdoc cref="VoiceEffects.NoiseSuppressionStrength"/>
    public double? NoiseSuppressionStrength
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Gate"/>
    public bool? Gate { get; init; }

    /// <inheritdoc cref="VoiceEffects.GateThreshold"/>
    public double? GateThreshold
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Equalizer"/>
    public bool? Equalizer { get; init; }

    /// <inheritdoc cref="VoiceEffects.Bass"/>
    public double? Bass
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Warmth"/>
    public double? Warmth
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Mids"/>
    public double? Mids
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Clarity"/>
    public double? Clarity
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Brightness"/>
    public double? Brightness
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <inheritdoc cref="VoiceEffects.Compressor"/>
    public bool? Compressor { get; init; }

    /// <inheritdoc cref="VoiceEffects.CompressorAmount"/>
    public double? CompressorAmount
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Copies values into the settings.
    /// </summary>
    /// <param name="effects">The values.</param>
    /// <returns>These settings with every value set. Keys this build does not know stay.</returns>
    public VoiceEffectSettings With(VoiceEffects effects) => this with
    {
        Gain = effects.Gain,
        LowCut = effects.LowCut,
        NoiseSuppression = effects.NoiseSuppression,
        NoiseSuppressionStrength = effects.NoiseSuppressionStrength,
        Gate = effects.Gate,
        GateThreshold = effects.GateThreshold,
        Equalizer = effects.Equalizer,
        Bass = effects.Bass,
        Warmth = effects.Warmth,
        Mids = effects.Mids,
        Clarity = effects.Clarity,
        Brightness = effects.Brightness,
        Compressor = effects.Compressor,
        CompressorAmount = effects.CompressorAmount,
    };

    /// <summary>
    /// Gets the values to use. One that is not set, or out of range by a mistake in the file, is the one of <paramref name="defaults"/>.
    /// </summary>
    internal VoiceEffects Resolve(VoiceEffects defaults) => new()
    {
        Gain = Within(Gain, VoiceEffects.MinGain, VoiceEffects.MaxGain) ?? defaults.Gain,
        LowCut = LowCut ?? defaults.LowCut,
        NoiseSuppression = NoiseSuppression ?? defaults.NoiseSuppression,
        NoiseSuppressionStrength = Within(NoiseSuppressionStrength, 0, 1) ?? defaults.NoiseSuppressionStrength,
        Gate = Gate ?? defaults.Gate,
        GateThreshold = Within(GateThreshold, VoiceEffects.MinGateThreshold, VoiceEffects.MaxGateThreshold) ?? defaults.GateThreshold,
        Equalizer = Equalizer ?? defaults.Equalizer,
        Bass = Tone(Bass) ?? defaults.Bass,
        Warmth = Tone(Warmth) ?? defaults.Warmth,
        Mids = Tone(Mids) ?? defaults.Mids,
        Clarity = Tone(Clarity) ?? defaults.Clarity,
        Brightness = Tone(Brightness) ?? defaults.Brightness,
        Compressor = Compressor ?? defaults.Compressor,
        CompressorAmount = Within(CompressorAmount, 0, 1) ?? defaults.CompressorAmount,
    };

    private static double? Tone(double? value) => Within(value, -VoiceEffects.MaxTone, VoiceEffects.MaxTone);

    private static double? Within(double? value, double min, double max) => value >= min && value <= max ? value : null;
}
