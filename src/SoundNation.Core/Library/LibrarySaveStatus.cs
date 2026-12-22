namespace SoundNation.Core.Library;

/// <summary>
/// Whether the library's changes are on disk.
/// </summary>
public enum LibrarySaveStatus
{
    /// <summary>Every change is saved.</summary>
    Saved,

    /// <summary>Changes are about to be saved.</summary>
    Pending,

    /// <summary>The last save failed. It is tried again until it works.</summary>
    Failed,
}
