namespace SoundNation.Audio;

/// <summary>
/// The lowest and the highest sample in a stretch of a sound; see <see cref="SoundClip.MeasurePeaks"/>.
/// </summary>
/// <param name="Min">The lowest sample.</param>
/// <param name="Max">The highest sample.</param>
public readonly record struct SamplePeak(float Min, float Max);
