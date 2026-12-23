using System.Collections.Immutable;
using SoundNation.Core.Localization;

namespace SoundNation.Core.Voice;

/// <summary>
/// The presets that come with SoundNation. Their values are only here: the settings hold copies of what was chosen.
/// </summary>
public static class VoicePresets
{
    /// <summary>The ID that stands for no preset: the values are the user's own.</summary>
    public const string NoneId = "none";

    /// <summary>The ID of the preset that is used until another is chosen.</summary>
    public const string ClearId = "clear";

    /// <summary>Gets the preset that is used until another is chosen.</summary>
    public static VoicePreset Clear => Make(ClearId, Texts.VoicePreset_Clear, new()
    {
        LowCut = true,
        NoiseSuppression = true,
        NoiseSuppressionStrength = 0.8,
        Equalizer = true,
        Warmth = -2,
        Clarity = 2,
        Brightness = 1,
        Compressor = true,
        CompressorAmount = 0.35,
    });

    /// <summary>Gets the presets in the order to show them.</summary>
    /// <remarks>
    /// Each also has a sensible value for what it leaves off, so that turning that on by hand starts from there. They are made anew
    /// each time, because the names follow the language.
    /// </remarks>
    public static ImmutableArray<VoicePreset> All =>
    [
        Clear,
        Make("noisy-room", Texts.VoicePreset_NoisyRoom, new()
        {
            LowCut = true,
            NoiseSuppression = true,
            NoiseSuppressionStrength = 1,
            Gate = true,
            GateThreshold = -48,
            Equalizer = true,
            Bass = -2,
            Warmth = -2,
            Clarity = 2,
            Compressor = true,
            CompressorAmount = 0.25,
        }),
        Make("broadcast", Texts.VoicePreset_Broadcast, new()
        {
            LowCut = true,
            NoiseSuppression = true,
            NoiseSuppressionStrength = 0.65,
            Gate = true,
            GateThreshold = -54,
            Equalizer = true,
            Bass = 2,
            Warmth = -2,
            Clarity = 2,
            Brightness = 1,
            Compressor = true,
            CompressorAmount = 0.65,
        }),
        Make("quiet-microphone", Texts.VoicePreset_QuietMicrophone, new()
        {
            Gain = 9,
            LowCut = true,
            NoiseSuppression = true,
            NoiseSuppressionStrength = 0.75,
            Equalizer = true,
            Warmth = -1,
            Clarity = 1,
            Compressor = true,
            CompressorAmount = 0.5,
        }),
        Make("noise-suppression", Texts.VoicePreset_NoiseSuppressionOnly, new()
        {
            NoiseSuppression = true,
            NoiseSuppressionStrength = 1,
        }),
    ];

    private static VoicePreset Make(string id, string name, VoiceEffects effects) => new(
        id,
        name,
        effects with
        {
            GateThreshold = effects.Gate ? effects.GateThreshold : -50,
            CompressorAmount = effects.Compressor ? effects.CompressorAmount : 0.35,
        },
        IsOwn: false);
}
