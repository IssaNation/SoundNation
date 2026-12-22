using SoundNation.Core.Backups;
using SoundNation.Core.Localization;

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
            { IsReadable: false } => Texts.Backups_Unreadable,
            { Reason: BackupReason.Daily } => Texts.Backups_ReasonDaily,
            { Reason: BackupReason.NewVersion } => Texts.Backups_ReasonNewVersion,
            { Reason: BackupReason.Restore } => Texts.Backups_ReasonRestore,
            _ => Texts.Backups_ReasonUnknown,
        };
        What = backup switch
        {
            { IsReadable: false } => "",
            { Parts: BackupParts.Settings } => Texts.Backups_OnlySettings,
            { Sounds: { } sounds } => TextFormat.Count(sounds, Texts.Common_SoundsOne, Texts.Common_SoundsOther),
            _ => "",
        };
        Name = What.Length == 0 ? Texts.Backups_RowName.With(When, Why) : Texts.Backups_RowNameWithSounds.With(When, What, Why);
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
