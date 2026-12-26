namespace SoundNation.App.VoiceChanging;

/// <summary>
/// What the user is asked to pick on their PC for the voice changer.
/// </summary>
internal enum VoicePick
{
    /// <summary>The folder of the engine.</summary>
    Engine,

    /// <summary>The file of one voice.</summary>
    Voice,

    /// <summary>A folder with voices.</summary>
    Folder,

    /// <summary>The folder that an engine goes into which is fetched.</summary>
    Place,
}
