using SoundNation.Core.Backups;

namespace SoundNation.App.Backups;

/// <summary>
/// What became of restoring a backup, in words for the user.
/// </summary>
internal static class BackupTexts
{
    /// <summary>
    /// Says what the start did because the user had asked for a backup to be restored.
    /// </summary>
    /// <returns>The words, or <see langword="null"/> if there was nothing to restore.</returns>
    public static string? DescribeStart(BackupStartReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report switch
        {
            { Restore: null } => null,
            { Restore: RestoreOutcome.Restored, Parts: BackupParts.Library } => "Your sounds and boards are those of the backup again.",
            { Restore: RestoreOutcome.Restored, Parts: BackupParts.Settings } => "Your settings are those of the backup again. The microphone is off.",
            { Restore: RestoreOutcome.Restored } => "Your sounds, boards and settings are those of the backup again. The microphone is off.",
            { Restore: { } outcome } => $"The backup was not restored. {DescribeProblem(outcome)}",
        };
    }

    /// <summary>
    /// Says why a backup cannot be restored.
    /// </summary>
    public static string DescribeProblem(RestoreOutcome outcome) => outcome switch
    {
        RestoreOutcome.BackupUnusable => "It is damaged or gone. Your sounds and settings are as they were.",
        RestoreOutcome.BackupIsNewer => "A newer version of SoundNation made it. Update SoundNation, then try again.",
        RestoreOutcome.LibraryIsNewer => "A newer version of SoundNation changed your sounds. Update SoundNation, then try again.",
        RestoreOutcome.PresentStateNotSaved => "What you have now could not be backed up first, so nothing was changed. The drive may be full.",
        _ => "The files could not be written, so nothing was changed. Another copy of SoundNation or another program may be using them.",
    };
}
