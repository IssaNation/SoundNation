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

    /// <summary>Makes the Game channel of the mixer louder.</summary>
    GameLouder,

    /// <summary>Makes the Game channel quieter.</summary>
    GameQuieter,

    /// <summary>Makes the Chat channel louder.</summary>
    ChatLouder,

    /// <summary>Makes the Chat channel quieter.</summary>
    ChatQuieter,

    /// <summary>Makes the Media channel louder.</summary>
    MediaLouder,

    /// <summary>Makes the Media channel quieter.</summary>
    MediaQuieter,

    /// <summary>Makes the Other channel louder.</summary>
    OtherLouder,

    /// <summary>Makes the Other channel quieter.</summary>
    OtherQuieter,

    /// <summary>Moves the balance towards the game.</summary>
    BalanceToGame,

    /// <summary>Moves the balance towards voice chat.</summary>
    BalanceToChat,

    /// <summary>Mutes everything, or ends that.</summary>
    MuteEverything,

    /// <summary>Switches Windows and what the user hears to the next device of their order.</summary>
    SwitchOutput,

    /// <summary>Turns the voice changer on or off.</summary>
    VoiceChanger,
}
