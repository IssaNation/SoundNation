namespace SoundNation.Audio.Library;

/// <summary>
/// The result of an import.
/// </summary>
/// <param name="Results">One result per file, in the order the files were given or found.</param>
/// <param name="HasMoreFiles">Whether there were more files than one import takes. The rest was left out.</param>
public sealed record SoundImportReport(IReadOnlyList<SoundImportResult> Results, bool HasMoreFiles);
