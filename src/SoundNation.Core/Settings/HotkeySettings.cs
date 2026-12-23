using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Settings;

/// <summary>
/// The hotkeys of the program itself, stored in the settings file under <c>hotkeys</c>. A sound's own hotkey
/// is stored with the sound.
/// </summary>
public sealed record HotkeySettings
{
    /// <summary>
    /// Gets a value indicating whether the user has turned hotkeys off. Only <see cref="Pause"/> works then.
    /// </summary>
    public bool Paused { get; init; }

    /// <summary>Gets the hotkey that stops all sounds.</summary>
    public HotkeySetting? StopAll { get; init; }

    /// <summary>Gets the hotkey that mutes and unmutes the microphone.</summary>
    public HotkeySetting? MuteMicrophone { get; init; }

    /// <summary>Gets the hotkey that turns hearing one's own microphone on and off.</summary>
    public HotkeySetting? HearYourself { get; init; }

    /// <summary>Gets the hotkey that turns all other hotkeys off and on.</summary>
    public HotkeySetting? Pause { get; init; }

    /// <summary>Gets the hotkey that makes the Game channel of the mixer louder.</summary>
    public HotkeySetting? GameLouder { get; init; }

    /// <summary>Gets the hotkey that makes the Game channel quieter.</summary>
    public HotkeySetting? GameQuieter { get; init; }

    /// <summary>Gets the hotkey that makes the Chat channel louder.</summary>
    public HotkeySetting? ChatLouder { get; init; }

    /// <summary>Gets the hotkey that makes the Chat channel quieter.</summary>
    public HotkeySetting? ChatQuieter { get; init; }

    /// <summary>Gets the hotkey that makes the Media channel louder.</summary>
    public HotkeySetting? MediaLouder { get; init; }

    /// <summary>Gets the hotkey that makes the Media channel quieter.</summary>
    public HotkeySetting? MediaQuieter { get; init; }

    /// <summary>Gets the hotkey that makes the Other channel louder.</summary>
    public HotkeySetting? OtherLouder { get; init; }

    /// <summary>Gets the hotkey that makes the Other channel quieter.</summary>
    public HotkeySetting? OtherQuieter { get; init; }

    /// <summary>Gets the hotkey that moves the balance towards the game.</summary>
    public HotkeySetting? BalanceToGame { get; init; }

    /// <summary>Gets the hotkey that moves the balance towards voice chat.</summary>
    public HotkeySetting? BalanceToChat { get; init; }

    /// <summary>Gets the hotkey that mutes everything, or ends that.</summary>
    public HotkeySetting? MuteEverything { get; init; }

    /// <summary>Gets the hotkey that switches to the next output.</summary>
    public HotkeySetting? SwitchOutput { get; init; }

    /// <summary>Gets the hotkey that turns the voice changer on or off.</summary>
    public HotkeySetting? VoiceChanger { get; init; }

    /// <summary>Gets whether a short tone tells the user that a hotkey muted or unmuted the microphone, or <see langword="null"/> for the default.</summary>
    public bool? MuteTones { get; init; }

    /// <summary>Gets whether to play these tones: yes unless turned off.</summary>
    [JsonIgnore]
    public bool EffectiveMuteTones => MuteTones ?? true;

    /// <summary>Gets whether the screen shows for a moment what a hotkey changed about a volume, the balance or a mute, or <see langword="null"/> for the default.</summary>
    public bool? ShowChanges { get; init; }

    /// <summary>Gets whether to show that: yes unless turned off.</summary>
    [JsonIgnore]
    public bool EffectiveShowChanges => ShowChanges ?? true;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Gets the hotkey of an action.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>Its hotkey, or <see langword="null"/> if it has none.</returns>
    public HotkeySetting? Get(HotkeyAction action) => action switch
    {
        HotkeyAction.StopAll => StopAll,
        HotkeyAction.MuteMicrophone => MuteMicrophone,
        HotkeyAction.HearYourself => HearYourself,
        HotkeyAction.Pause => Pause,
        HotkeyAction.GameLouder => GameLouder,
        HotkeyAction.GameQuieter => GameQuieter,
        HotkeyAction.ChatLouder => ChatLouder,
        HotkeyAction.ChatQuieter => ChatQuieter,
        HotkeyAction.MediaLouder => MediaLouder,
        HotkeyAction.MediaQuieter => MediaQuieter,
        HotkeyAction.OtherLouder => OtherLouder,
        HotkeyAction.OtherQuieter => OtherQuieter,
        HotkeyAction.BalanceToGame => BalanceToGame,
        HotkeyAction.BalanceToChat => BalanceToChat,
        HotkeyAction.MuteEverything => MuteEverything,
        HotkeyAction.SwitchOutput => SwitchOutput,
        HotkeyAction.VoiceChanger => VoiceChanger,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action."),
    };

    /// <summary>
    /// Changes the hotkey of an action.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="hotkey">Its new hotkey, or <see langword="null"/> for none.</param>
    /// <returns>The changed settings.</returns>
    public HotkeySettings With(HotkeyAction action, HotkeySetting? hotkey) => action switch
    {
        HotkeyAction.StopAll => this with { StopAll = hotkey },
        HotkeyAction.MuteMicrophone => this with { MuteMicrophone = hotkey },
        HotkeyAction.HearYourself => this with { HearYourself = hotkey },
        HotkeyAction.Pause => this with { Pause = hotkey },
        HotkeyAction.GameLouder => this with { GameLouder = hotkey },
        HotkeyAction.GameQuieter => this with { GameQuieter = hotkey },
        HotkeyAction.ChatLouder => this with { ChatLouder = hotkey },
        HotkeyAction.ChatQuieter => this with { ChatQuieter = hotkey },
        HotkeyAction.MediaLouder => this with { MediaLouder = hotkey },
        HotkeyAction.MediaQuieter => this with { MediaQuieter = hotkey },
        HotkeyAction.OtherLouder => this with { OtherLouder = hotkey },
        HotkeyAction.OtherQuieter => this with { OtherQuieter = hotkey },
        HotkeyAction.BalanceToGame => this with { BalanceToGame = hotkey },
        HotkeyAction.BalanceToChat => this with { BalanceToChat = hotkey },
        HotkeyAction.MuteEverything => this with { MuteEverything = hotkey },
        HotkeyAction.SwitchOutput => this with { SwitchOutput = hotkey },
        HotkeyAction.VoiceChanger => this with { VoiceChanger = hotkey },
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action."),
    };
}
