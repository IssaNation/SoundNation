namespace SoundNation.App.Soundboard;

/// <summary>
/// What the user is asked to pick on their PC.
/// </summary>
internal enum SoundPick
{
    /// <summary>One sound file.</summary>
    OneFile,

    /// <summary>One or more sound files.</summary>
    Files,

    /// <summary>One or more folders.</summary>
    Folder,

    /// <summary>One sound pack.</summary>
    Pack,
}
