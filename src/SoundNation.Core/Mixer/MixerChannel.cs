namespace SoundNation.Core.Mixer;

/// <summary>
/// The channels that hold other apps, in the order they are shown.
/// </summary>
public enum MixerChannel
{
    /// <summary>Games.</summary>
    Game,

    /// <summary>Voice chat.</summary>
    Chat,

    /// <summary>Browsers and players.</summary>
    Media,

    /// <summary>Everything else, and Windows' own sounds.</summary>
    Other,
}
