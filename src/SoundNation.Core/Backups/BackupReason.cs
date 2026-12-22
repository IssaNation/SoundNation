namespace SoundNation.Core.Backups;

/// <summary>
/// Why a backup was made.
/// </summary>
public enum BackupReason
{
    /// <summary>A newer version of SoundNation made it for a reason this one does not know.</summary>
    Unknown,

    /// <summary>It was the first start of a day after something had changed.</summary>
    Daily,

    /// <summary>Another version of SoundNation was about to use the files for the first time.</summary>
    NewVersion,

    /// <summary>Another backup was about to be restored.</summary>
    Restore,
}
