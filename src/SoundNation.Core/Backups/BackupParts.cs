namespace SoundNation.Core.Backups;

/// <summary>
/// What a backup holds, or what is restored from it.
/// </summary>
[Flags]
public enum BackupParts
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>The sounds and boards: <c>library.json</c>.</summary>
    Library = 1,

    /// <summary>The settings: <c>settings.json</c>.</summary>
    Settings = 2,
}
