namespace SoundNation.Core.Settings;

/// <summary>
/// What a hotkey can do besides playing a sound.
/// </summary>
public enum HotkeyAction
{
    /// <summary>Stops all sounds.</summary>
    StopAll,

    /// <summary>Mutes or unmutes the microphone.</summary>
    MuteMicrophone,

    /// <summary>Turns hearing one's own microphone on or off.</summary>
    HearYourself,

    /// <summary>Turns all other hotkeys off or on.</summary>
    Pause,
}
