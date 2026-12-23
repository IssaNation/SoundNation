namespace SoundNation.Core.Voice;

/// <summary>
/// The values to run the effects on the user's voice with. The default, with everything off, leaves the voice as it is.
/// </summary>
/// <remarks>
/// They work in this order: gain, low cut, noise suppression, gate, tone, evening out, and a limiter whenever one of them is on.
/// </remarks>
public readonly record struct VoiceEffects
{
    /// <summary>The lowest gain, in dB.</summary>
    public const double MinGain = -12;

    /// <summary>The highest gain, in dB.</summary>
    public const double MaxGain = 30;

    /// <summary>The lowest threshold of the gate, in dBFS.</summary>
    public const double MinGateThreshold = -80;

    /// <summary>The highest threshold of the gate, in dBFS.</summary>
    public const double MaxGateThreshold = -10;

    /// <summary>The most that a band of the tone is turned up or down, in dB.</summary>
    public const double MaxTone = 12;

    /// <summary>Gets the gain in dB, before everything else.</summary>
    public double Gain { get; init; }

    /// <summary>Gets a value indicating whether rumble below the voice is taken out.</summary>
    public bool LowCut { get; init; }

    /// <summary>Gets a value indicating whether noise is taken out.</summary>
    public bool NoiseSuppression { get; init; }

    /// <summary>Gets how far noise is turned down, from 0 (not at all) to 1 (as far as possible).</summary>
    public double NoiseSuppressionStrength { get; init; }

    /// <summary>Gets a value indicating whether the voice is silent while it is below <see cref="GateThreshold"/>.</summary>
    public bool Gate { get; init; }

    /// <summary>Gets the level that opens the gate, in dBFS.</summary>
    public double GateThreshold { get; init; }

    /// <summary>Gets a value indicating whether the five bands below are used.</summary>
    public bool Equalizer { get; init; }

    /// <summary>Gets the gain of the lowest part of a voice, in dB.</summary>
    public double Bass { get; init; }

    /// <summary>Gets the gain around 250 Hz, in dB: fullness, and too much of it sounds muffled.</summary>
    public double Warmth { get; init; }

    /// <summary>Gets the gain around 1 kHz, in dB.</summary>
    public double Mids { get; init; }

    /// <summary>Gets the gain around 3.5 kHz, in dB: what makes words easy to understand.</summary>
    public double Clarity { get; init; }

    /// <summary>Gets the gain above 8 kHz, in dB.</summary>
    public double Brightness { get; init; }

    /// <summary>Gets a value indicating whether quiet words are made louder and loud ones softer.</summary>
    public bool Compressor { get; init; }

    /// <summary>Gets how much, from 0 (not at all) to 1.</summary>
    public double CompressorAmount { get; init; }

    /// <summary>Gets a value indicating whether these values leave the voice exactly as it is.</summary>
    public bool IsNeutral =>
        Gain == 0
        && !LowCut
        && !NoiseSuppression
        && !Gate
        && !(Equalizer && (Bass != 0 || Warmth != 0 || Mids != 0 || Clarity != 0 || Brightness != 0))
        && !(Compressor && CompressorAmount != 0);
}
