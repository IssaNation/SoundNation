namespace SoundNation.Core.Backups;

/// <summary>
/// What <see cref="BackupStore.RunAtStart"/> did that the user has to know.
/// </summary>
/// <param name="Restore">What became of a restore the user had asked for, or <see langword="null"/> if there was none.</param>
/// <param name="Parts">What was to be restored.</param>
/// <param name="BackupUtc">When the backup was made, if that is known.</param>
public sealed record BackupStartReport(RestoreOutcome? Restore = null, BackupParts Parts = BackupParts.None, DateTimeOffset? BackupUtc = null);
