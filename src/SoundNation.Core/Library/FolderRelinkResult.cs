namespace SoundNation.Core.Library;

/// <summary>
/// The result of looking for missing files in a folder.
/// </summary>
/// <param name="Restored">How many sounds have their file again.</param>
/// <param name="StillMissing">How many sounds are still missing or damaged.</param>
public readonly record struct FolderRelinkResult(int Restored, int StillMissing);
