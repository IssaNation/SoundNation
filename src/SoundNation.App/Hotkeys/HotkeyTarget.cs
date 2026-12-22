using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// What a hotkey belongs to: an action of the program or a sound.
/// </summary>
internal readonly record struct HotkeyTarget
{
    private const string SoundPrefix = "sound.";
    private const string ActionPrefix = "app.";

    private HotkeyTarget(HotkeyAction? action, SoundId sound)
    {
        Action = action;
        Sound = sound;
    }

    /// <summary>Gets the action, or <see langword="null"/> for a sound.</summary>
    public HotkeyAction? Action { get; }

    /// <summary>Gets the sound, if <see cref="Action"/> is <see langword="null"/>.</summary>
    public SoundId Sound { get; }

    /// <summary>Gets its name in the hotkey map.</summary>
    public string ActionId => Action is { } action ? ActionPrefix + action : SoundPrefix + Sound.Value.ToString("N");

    public static implicit operator HotkeyTarget(HotkeyAction action) => new(action, default);

    public static implicit operator HotkeyTarget(SoundId sound) => new(null, sound);

    /// <summary>
    /// Reads back an <see cref="ActionId"/>.
    /// </summary>
    public static HotkeyTarget Parse(string actionId) => actionId.StartsWith(SoundPrefix, StringComparison.Ordinal)
        ? new SoundId(Guid.ParseExact(actionId[SoundPrefix.Length..], "N"))
        : Enum.Parse<HotkeyAction>(actionId[ActionPrefix.Length..]);
}
