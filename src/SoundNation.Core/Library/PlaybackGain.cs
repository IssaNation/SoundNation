namespace SoundNation.Core.Library;

/// <summary>
/// Works out how loud a sound is played: loudness normalization plus the sound's own volume.
/// </summary>
/// <remarks>
/// The gain is computed at play time from the stored measurements, so changing the target never
/// changes the library. A normalized sound playing alone at its default volume stays below the
/// output limiter, so it is never squashed; a raised volume or overlapping sounds can reach it.
/// </remarks>
public static class PlaybackGain
{
    /// <summary>The default loudness target in LUFS.</summary>
    public const double DefaultTargetLufs = -18;

    /// <summary>The lowest accepted loudness target in LUFS.</summary>
    public const double MinTargetLufs = -30;

    /// <summary>The highest accepted loudness target in LUFS.</summary>
    public const double MaxTargetLufs = -10;

    /// <summary>The most that normalization raises a quiet sound, in dB, so its noise is not raised with it.</summary>
    public const double MaxBoostDb = 12;

    /// <summary>Normalization keeps the true peak at or below this. It equals the output limiter's ceiling.</summary>
    public const double CeilingDbtp = -1;

    /// <summary>The lowest volume of a sound in dB, which means silent.</summary>
    public const double MinVolumeDb = -60;

    /// <summary>The highest volume of a sound in dB.</summary>
    public const double MaxVolumeDb = 12;

    /// <summary>
    /// Gets the normalization gain in dB, or 0 when the sound was not measured or is silent.
    /// </summary>
    /// <param name="analysis">The sound's measurements, if it has any.</param>
    /// <param name="targetLufs">The loudness to aim for. Clamped to the accepted range; not a number means the default.</param>
    /// <returns>The gain in dB; negative for a cut.</returns>
    public static double NormalizationDb(SoundAnalysis? analysis, double targetLufs)
    {
        if (analysis?.IntegratedLufs is not { } loudness || !double.IsFinite(loudness))
        {
            return 0;
        }

        var target = double.IsNaN(targetLufs) ? DefaultTargetLufs : Math.Clamp(targetLufs, MinTargetLufs, MaxTargetLufs);
        var gain = Math.Min(target - loudness, MaxBoostDb);
        return analysis.TruePeakDbtp is { } peak && double.IsFinite(peak)
            ? Math.Min(gain, CeilingDbtp - peak)
            : gain;
    }

    /// <summary>
    /// Gets the linear gain to play a sound with.
    /// </summary>
    /// <param name="analysis">The sound's measurements, if it has any.</param>
    /// <param name="volumeDb">The sound's own volume in dB. Not a number means 0.</param>
    /// <param name="normalize">Whether to even out loudness.</param>
    /// <param name="targetLufs">The loudness to aim for.</param>
    /// <returns>A linear gain from 0 to just under 16 (+24 dB), the range the audio engine accepts.</returns>
    public static float Linear(SoundAnalysis? analysis, double volumeDb, bool normalize, double targetLufs = DefaultTargetLufs)
    {
        if (volumeDb <= MinVolumeDb)
        {
            return 0;
        }

        var volume = double.IsNaN(volumeDb) ? 0 : Math.Min(volumeDb, MaxVolumeDb);
        var total = volume + (normalize ? NormalizationDb(analysis, targetLufs) : 0);
        return (float)Math.Pow(10, total / 20);
    }
}
