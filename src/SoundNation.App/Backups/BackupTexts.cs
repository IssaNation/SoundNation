using SoundNation.Core.Backups;
using SoundNation.Core.Localization;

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
            { Restore: RestoreOutcome.Restored, Parts: BackupParts.Library } => Texts.Backups_RestoredLibrary,
            { Restore: RestoreOutcome.Restored, Parts: BackupParts.Settings } => Texts.Backups_RestoredSettings,
            { Restore: RestoreOutcome.Restored } => Texts.Backups_RestoredAll,
            { Restore: { } outcome } => $"{Texts.Backups_NotRestored} {DescribeProblem(outcome)}",
        };
    }

    /// <summary>
    /// Says why a backup cannot be restored.
    /// </summary>
    public static string DescribeProblem(RestoreOutcome outcome) => outcome switch
    {
        RestoreOutcome.BackupUnusable => Texts.Backups_ProblemUnusable,
        RestoreOutcome.BackupIsNewer => Texts.Backups_ProblemBackupNewer,
        RestoreOutcome.LibraryIsNewer => Texts.Backups_ProblemLibraryNewer,
        RestoreOutcome.PresentStateNotSaved => Texts.Backups_ProblemNotSaved,
        _ => Texts.Backups_ProblemFailed,
    };
}
