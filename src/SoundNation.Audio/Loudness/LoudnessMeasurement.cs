namespace SoundNation.Audio.Loudness;

/// <summary>
/// The result of <see cref="LoudnessMeter.Measure"/>.
/// </summary>
/// <param name="IntegratedLufs">The integrated loudness of the audible part in LUFS, or null when the sound is silent.</param>
/// <param name="TruePeakDbtp">The true peak of the whole sound in dBTP, or null when every sample is zero.</param>
/// <param name="AudibleStartFrame">The first frame above -60 dBFS. Equal to the end when there is none.</param>
/// <param name="AudibleEndFrame">The frame after the last one above -60 dBFS.</param>
internal readonly record struct LoudnessMeasurement(
    double? IntegratedLufs,
    double? TruePeakDbtp,
    long AudibleStartFrame,
    long AudibleEndFrame);
