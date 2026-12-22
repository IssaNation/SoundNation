namespace SoundNation.Core.Library;

/// <summary>
/// Why a library can be played but not changed.
/// </summary>
public enum LibraryReadOnlyReason
{
    /// <summary>The library can be changed.</summary>
    None,

    /// <summary>A newer version of SoundNation wrote it, and saving here would lose what that version added.</summary>
    NewerVersion,

    /// <summary>Another running copy of SoundNation has it open.</summary>
    InUseElsewhere,

    /// <summary>Its folder cannot be written to.</summary>
    FolderNotWritable,

    /// <summary>Its file is larger than SoundNation accepts, so it was not read.</summary>
    TooLarge,
}
