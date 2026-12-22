using SoundNation.Audio.Import;
using SoundNation.Core.Library;

namespace SoundNation.Audio.Library;

/// <summary>
/// The result of loading a sound into memory.
/// </summary>
/// <param name="Outcome">What happened.</param>
public sealed record SoundLoadResult(SoundLoadOutcome Outcome)
{
    /// <summary>Gets the sound, ready to play, when it was loaded.</summary>
    public SoundClip? Clip { get; init; }

    /// <summary>Gets what to tell the user when a file could not be loaded.</summary>
    public string? Message { get; init; }

    /// <summary>Gets the measurements of a sound that was decoded just now.</summary>
    internal SoundAnalysis? Analysis { get; init; }

    /// <summary>Gets the decoder's warnings about a sound that was decoded just now.</summary>
    internal IReadOnlyList<SoundDecodeWarning> Warnings { get; init; } = [];
}
