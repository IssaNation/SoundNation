using System.Collections.Immutable;
using SoundNation.Core.Voice;

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// The values of the effects, worked out for <see cref="VoiceChain"/>. An effect that is off has the value with which it does nothing,
/// so that turning it on or off is a change of values like any other.
/// </summary>
/// <remarks>
/// Immutable: the control side makes a new one for every change, and the capture thread always sees one that was really set.
/// </remarks>
internal sealed class VoiceChainValues
{
    /// <summary>The number of bands of the tone.</summary>
    public const int ToneBands = 5;

    private const double LowCutFrequency = 80;
    private const double BellWidth = 0.9;

    /// <param name="effects">The values to work out. They are within their limits.</param>
    public VoiceChainValues(VoiceEffects effects)
    {
        Effects = effects;
        Way = effects.IsNeutral ? VoiceWay.Untouched : effects.NoiseSuppression ? VoiceWay.Suppressed : VoiceWay.Direct;
        Gain = (float)Math.Pow(10, effects.Gain / 20);
        LowCut = effects.LowCut ? BiquadCoefficients.LowCut(LowCutFrequency) : BiquadCoefficients.Identity;

        // The ear hears in decibels. If 80 % left a fifth of the noise, that would be only 14 dB less; like this it is 36.
        Strength = (float)(1 - ((Math.Pow(100, 1 - effects.NoiseSuppressionStrength) - 1) / 99));
        GateThreshold = effects.Gate ? Math.Pow(10, effects.GateThreshold / 10) : 0;
        Tone = effects.Equalizer
            ? [
                BiquadCoefficients.LowShelf(120, effects.Bass),
                BiquadCoefficients.Bell(250, BellWidth, effects.Warmth),
                BiquadCoefficients.Bell(1000, BellWidth, effects.Mids),
                BiquadCoefficients.Bell(3500, BellWidth, effects.Clarity),
                BiquadCoefficients.HighShelf(8000, effects.Brightness),
            ]
            : [.. Enumerable.Repeat(BiquadCoefficients.Identity, ToneBands)];
        CompressorAmount = effects.Compressor ? (float)effects.CompressorAmount : 0f;
    }

    /// <summary>Gets what they were worked out from.</summary>
    public VoiceEffects Effects { get; }

    /// <summary>Gets the way that a voice with these values takes.</summary>
    public VoiceWay Way { get; }

    /// <summary>Gets the linear gain.</summary>
    public float Gain { get; }

    /// <summary>Gets the filter against rumble.</summary>
    public BiquadCoefficients LowCut { get; }

    /// <summary>Gets the part of the noise that is taken away, from 0 to 1: that of <see cref="INoiseSuppressor.Process"/>.</summary>
    public float Strength { get; }

    /// <summary>Gets the mean square that opens the gate. At 0 it is always open.</summary>
    public double GateThreshold { get; }

    /// <summary>Gets the filters of the tone.</summary>
    public ImmutableArray<BiquadCoefficients> Tone { get; }

    /// <summary>Gets how much the compressor does, from 0 to 1.</summary>
    public float CompressorAmount { get; }
}
