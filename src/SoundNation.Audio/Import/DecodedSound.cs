using SoundNation.Core.Library;

namespace SoundNation.Audio.Import;

/// <summary>
/// A decoded file.
/// </summary>
/// <param name="Clip">The sound, ready to play.</param>
/// <param name="Analysis">Its measurements, or <see langword="null"/> when <see cref="SoundDecodeOptions.Measure"/> is off.</param>
/// <param name="Warnings">What the user should know about the file. Usually empty.</param>
public sealed record DecodedSound(SoundClip Clip, SoundAnalysis? Analysis, IReadOnlyList<SoundDecodeWarning> Warnings);
