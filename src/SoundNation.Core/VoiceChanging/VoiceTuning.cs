namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// How a voice of the voice changer is used.
/// </summary>
/// <param name="Pitch">How much higher the voice gets, in semitones.</param>
/// <param name="Formant">How much the sound of the mouth and throat is moved up, in semitones, without the pitch.</param>
/// <param name="IndexRate">How much of the pronunciation comes from the voice's index, from 0 to 1.</param>
/// <param name="VolumeRate">Whether the voice is as loud as what was said, at 0, or as loud as it was trained, at 1.</param>
public readonly record struct VoiceTuning(double Pitch, double Formant, double IndexRate, double VolumeRate)
{
    /// <summary>The most that <see cref="Pitch"/> goes up or down.</summary>
    public const double MaxPitch = 24;

    /// <summary>The most that <see cref="Formant"/> goes up or down.</summary>
    public const double MaxFormant = 12;

    /// <summary>Gets what a voice begins with that says nothing about it.</summary>
    public static VoiceTuning Default { get; } = new(0, 0, 0.5, 0.5);

    /// <summary>
    /// Brings all values within their limits.
    /// </summary>
    public VoiceTuning Clamp() => new(
        Limit(Pitch, -MaxPitch, MaxPitch, Default.Pitch),
        Limit(Formant, -MaxFormant, MaxFormant, Default.Formant),
        Limit(IndexRate, 0, 1, Default.IndexRate),
        Limit(VolumeRate, 0, 1, Default.VolumeRate));

    private static double Limit(double value, double min, double max, double other) => double.IsFinite(value) ? Math.Clamp(value, min, max) : other;
}
