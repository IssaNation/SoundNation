namespace SoundNation.Core.Storage;

/// <summary>
/// How a stored document was loaded.
/// </summary>
public enum DocumentLoadOutcome
{
    /// <summary>The stored document was read.</summary>
    Loaded,

    /// <summary>Nothing has been saved yet, so the defaults are used.</summary>
    NothingSaved,

    /// <summary>The document was missing or unreadable, and the copy from the save before it was used.</summary>
    RecoveredFromPreviousCopy,

    /// <summary>The document was unreadable and there was no usable previous copy, so it was reset.</summary>
    Reset,

    /// <summary>The file is larger than this build accepts. It is left untouched and nothing is saved.</summary>
    TooLarge,

    /// <summary>A newer build wrote a document this build cannot read. It is left untouched and nothing is saved.</summary>
    NewerVersion,
}
