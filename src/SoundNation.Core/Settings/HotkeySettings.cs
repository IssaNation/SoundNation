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

    /// <summary>Gets whether a short tone tells the user that a hotkey muted or unmuted the microphone, or <see langword="null"/> for the default.</summary>
    public bool? MuteTones { get; init; }

    /// <summary>Gets whether to play these tones: yes unless turned off.</summary>
    [JsonIgnore]
    public bool EffectiveMuteTones => MuteTones ?? true;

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
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action."),
    };
}
