using System.Text;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Localization;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// Hotkeys in words, with the names the keys have on the user's keyboard.
/// </summary>
internal static class HotkeyText
{
    /// <summary>
    /// Gets a chord as it is shown, such as "Ctrl + Num 1".
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns>The text; empty for an empty chord.</returns>
    public static string Format(Chord chord) => Format(chord, " + ", null);

    /// <summary>
    /// Gets a chord as short as it can still be told, for a tile: "Ctrl+Num 1", "Mouse 4".
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns>The text; empty for an empty chord.</returns>
    public static string FormatShort(Chord chord)
    {
        var name = chord.MouseButton switch
        {
            HotkeyMouseButton.X1 => Texts.Key_Mouse4Short,
            HotkeyMouseButton.X2 => Texts.Key_Mouse5Short,
            _ => null,
        };
        return Format(chord, "+", name);
    }

    /// <summary>
    /// Gets why a chord is likely to fire by accident.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns>A sentence, or <see langword="null"/> if it is not.</returns>
    public static string? Warn(Chord chord) => chord.IsEmpty ? null : chord.Risk switch
    {
        ChordRisk.None => null,
        ChordRisk.CommonKey => Texts.Hotkey_WarnCommonKey,
        ChordRisk.ModifierKey => Texts.Hotkey_WarnModifier,
        ChordRisk.LockKey => Texts.Hotkey_WarnLock,
        ChordRisk.ClickButton => Texts.Hotkey_WarnClick,
        ChordRisk.AltGrCharacter => Texts.Hotkey_WarnAltGr,
        _ => Texts.Hotkey_WarnSystem,
    };

    private static string Format(Chord chord, string separator, string? shortName)
    {
        if (chord.IsEmpty)
        {
            return "";
        }

        var text = new StringBuilder();
        Add(HotkeyModifiers.Ctrl, Texts.Key_Ctrl);
        Add(HotkeyModifiers.Alt, Texts.Key_Alt);
        Add(HotkeyModifiers.Shift, Texts.Key_Shift);
        Add(HotkeyModifiers.Win, Texts.Key_Win);
        return text.Append(shortName ?? (chord.IsMouse ? NameOf(chord.MouseButton) : NameOf(chord.Key))).ToString();

        void Add(HotkeyModifiers modifier, string name)
        {
            if (chord.Modifiers.HasFlag(modifier))
            {
                text.Append(name).Append(separator);
            }
        }
    }

    // The physical buttons, whatever the mouse calls them.
    private static string NameOf(HotkeyMouseButton button) => button switch
    {
        HotkeyMouseButton.Left => Texts.Key_MouseLeft,
        HotkeyMouseButton.Right => Texts.Key_MouseRight,
        HotkeyMouseButton.Middle => Texts.Key_MouseMiddle,
        HotkeyMouseButton.X1 => Texts.Key_Mouse4,
        _ => Texts.Key_Mouse5,
    };

    // Windows has no name for the media keys. For what is left, the one in the settings file has to do.
    private static string NameOf(KeyId key) => KeyDisplayNames.GetName(key) is { } name && !string.IsNullOrWhiteSpace(name) ? name : key.ToString() switch
    {
        "MediaPrevious" => Texts.Key_MediaPrevious,
        "MediaNext" => Texts.Key_MediaNext,
        "MediaPlayPause" => Texts.Key_MediaPlayPause,
        "MediaStop" => Texts.Key_MediaStop,
        "MediaSelect" => Texts.Key_MediaSelect,
        "VolumeMute" => Texts.Key_VolumeMute,
        "VolumeDown" => Texts.Key_VolumeDown,
        "VolumeUp" => Texts.Key_VolumeUp,
        "BrowserHome" => Texts.Key_BrowserHome,
        "BrowserSearch" => Texts.Key_BrowserSearch,
        "BrowserFavorites" => Texts.Key_BrowserFavorites,
        "BrowserRefresh" => Texts.Key_BrowserRefresh,
        "BrowserStop" => Texts.Key_BrowserStop,
        "BrowserForward" => Texts.Key_BrowserForward,
        "BrowserBack" => Texts.Key_BrowserBack,
        "LaunchApp1" => Texts.Key_LaunchApp1,
        "LaunchApp2" => Texts.Key_LaunchApp2,
        "LaunchMail" => Texts.Key_LaunchMail,
        "Power" => Texts.Key_Power,
        "Sleep" => Texts.Key_Sleep,
        "WakeUp" => Texts.Key_WakeUp,
        var other => other,
    };
}
