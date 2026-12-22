namespace SoundNation.Core.Backups;

/// <summary>
/// A backup in the list of backups.
/// </summary>
/// <param name="FileName">The name of its file.</param>
/// <param name="CreatedUtc">When it was made.</param>
/// <param name="Reason">Why it was made.</param>
public sealed record Backup(string FileName, DateTimeOffset CreatedUtc, BackupReason Reason)
{
    /// <summary>Gets a value indicating whether it can be read by this version of SoundNation.</summary>
    public bool IsReadable { get; init; }

    /// <summary>Gets how many sounds the library had, or <see langword="null"/> if that is not known.</summary>
    public int? Sounds { get; init; }

    /// <summary>Gets what can be restored from it.</summary>
    public BackupParts Parts { get; init; }
}
