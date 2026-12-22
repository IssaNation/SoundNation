namespace SoundNation.Audio.Library;

/// <summary>
/// How far an import is.
/// </summary>
/// <param name="Completed">How many files are done.</param>
/// <param name="Total">How many files there are.</param>
/// <param name="Latest">The result of the file that was finished just now.</param>
public sealed record SoundImportProgress(int Completed, int Total, SoundImportResult Latest);
