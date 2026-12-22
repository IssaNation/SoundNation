namespace SoundNation.Core.Storage;

/// <summary>
/// A loaded document and how it was loaded.
/// </summary>
/// <param name="Document">The document to use.</param>
/// <param name="Outcome">Where it came from.</param>
/// <param name="KeptAs">The full path where an unreadable file was kept by this load, if there was one.</param>
/// <param name="NeedsSave">Whether the file does not hold <paramref name="Document"/> although it should,
/// because writing a recovered or reset document back failed.</param>
internal sealed record DocumentLoad<T>(T Document, DocumentLoadOutcome Outcome, string? KeptAs = null, bool NeedsSave = false);
