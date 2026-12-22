namespace SoundNation.Core.Library;

/// <summary>
/// What a <see cref="LibraryChange"/> changed.
/// </summary>
public enum LibraryChangeKind
{
    /// <summary>Sounds were added, possibly to a board.</summary>
    SoundsAdded,

    /// <summary>Sounds were removed, also from their boards.</summary>
    SoundsRemoved,

    /// <summary>The name, volume or loudness choice of sounds changed.</summary>
    SoundsEdited,

    /// <summary>Sounds got another file, so anything decoded from the old one is out of date.</summary>
    MediaReplaced,

    /// <summary>Sounds were measured again.</summary>
    AnalysisUpdated,

    /// <summary>Boards were added, removed, renamed or reordered, or the sounds on them changed.</summary>
    BoardsChanged,
}
