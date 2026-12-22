namespace SoundNation.Core.Packs;

/// <summary>
/// Why a sound pack was refused, or could not be made.
/// </summary>
public enum PackProblem
{
    /// <summary>The file is no sound pack.</summary>
    NotAPack,

    /// <summary>It is a sound pack, but something in it is missing, wrong or not allowed.</summary>
    Damaged,

    /// <summary>A newer version of SoundNation made the pack, and this one cannot read it.</summary>
    NewerVersion,

    /// <summary>The pack is too large, or has too many sounds.</summary>
    TooLarge,

    /// <summary>The sounds in the pack are too long, all together.</summary>
    TooLong,

    /// <summary>One sound's file is damaged or cannot be decoded.</summary>
    UnusableSound,

    /// <summary>The library would become too large with these sounds.</summary>
    LibraryFull,
}
