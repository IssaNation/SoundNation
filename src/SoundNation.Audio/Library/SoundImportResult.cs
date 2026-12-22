using SoundNation.Audio.Import;
using SoundNation.Core.Library;

namespace SoundNation.Audio.Library;

/// <summary>
/// What importing one file did.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Outcome">What happened.</param>
public sealed record SoundImportResult(string Path, SoundImportOutcome Outcome)
{
    /// <summary>Gets the sound that was added, or the one that was there already.</summary>
    public SoundId? Sound { get; init; }

    /// <summary>Gets what to tell the user when the file was not imported.</summary>
    public string? Message { get; init; }

    /// <summary>Gets what the user should know about an imported file. Usually empty.</summary>
    public IReadOnlyList<SoundDecodeWarning> Warnings { get; init; } = [];
}
