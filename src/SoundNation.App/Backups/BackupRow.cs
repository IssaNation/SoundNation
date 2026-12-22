using SoundNation.Core.Backups;

namespace SoundNation.App.Backups;

/// <summary>
/// A backup in words, for the list on the Settings page.
/// </summary>
internal sealed class BackupRow
{
    public BackupRow(Backup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        Backup = backup;
        When = $"{backup.CreatedUtc.ToLocalTime():g}";
        Why = backup switch
        {
            { IsReadable: false } => "This backup cannot be read",
            { Reason: BackupReason.Daily } => "Made at the first start of the day",
            { Reason: BackupReason.NewVersion } => "Made before another version of SoundNation was used",
            { Reason: BackupReason.Restore } => "Made before a backup was restored",
            _ => "Made by another version of SoundNation",
        };
        What = backup switch
        {
            { IsReadable: false } => "",
            { Parts: BackupParts.Settings } => "Only settings",
            { Sounds: 1 } => "1 sound",
            { Sounds: { } sounds } => $"{sounds:N0} sounds",
            _ => "",
        };
        Name = What.Length == 0 ? $"{When}. {Why}." : $"{When}. {What}. {Why}.";
    }

    /// <summary>Gets the backup.</summary>
    public Backup Backup { get; }

    /// <summary>Gets when it was made.</summary>
    public string When { get; }

    /// <summary>Gets what is in it.</summary>
    public string What { get; }

    /// <summary>Gets why it was made.</summary>
    public string Why { get; }

    /// <summary>Gets all of it, for screen readers.</summary>
    public string Name { get; }

    /// <inheritdoc/>
    public override string ToString() => Name;
}
