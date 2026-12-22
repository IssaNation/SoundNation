namespace SoundNation.Core.Backups;

/// <summary>
/// What became of a restore the user asked for.
/// </summary>
public enum RestoreOutcome
{
    /// <summary>The files are those of the backup, except for what is never restored.</summary>
    Restored,

    /// <summary>The request could not be read, or its backup is gone or damaged. Nothing was changed.</summary>
    BackupUnusable,

    /// <summary>A newer version of SoundNation made the backup. Nothing was changed.</summary>
    BackupIsNewer,

    /// <summary>A newer version of SoundNation made the library that would be replaced. Nothing was changed.</summary>
    LibraryIsNewer,

    /// <summary>The files as they are now could not be backed up first. Nothing was changed.</summary>
    PresentStateNotSaved,

    /// <summary>The files could not be replaced. They are as they were before.</summary>
    Failed,
}
