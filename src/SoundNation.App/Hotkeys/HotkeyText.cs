using System.Text;
using SoundNation.Core.Hotkeys;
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
    public static string Format(Chord chord)
    {
        if (chord.IsEmpty)
        {
            return "";
        }

        var text = new StringBuilder();
        Add(HotkeyModifiers.Ctrl, "Ctrl");
        Add(HotkeyModifiers.Alt, "Alt");
        Add(HotkeyModifiers.Shift, "Shift");
        Add(HotkeyModifiers.Win, "Win");
        return text.Append(chord.IsMouse ? NameOf(chord.MouseButton) : NameOf(chord.Key)).ToString();

        void Add(HotkeyModifiers modifier, string name)
        {
            if (chord.Modifiers.HasFlag(modifier))
            {
                text.Append(name).Append(" + ");
            }
        }
    }

    /// <summary>
    /// Gets a chord as short as it can still be told, for a tile: "Ctrl+Num 1", "Mouse 4".
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns>The text; empty for an empty chord.</returns>
    public static string FormatShort(Chord chord)
    {
        var text = Format(chord).Replace(" + ", "+", StringComparison.Ordinal);
        return chord.IsMouse && text.IndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? text[..end] : text;
    }

    /// <summary>
    /// Gets why a chord is likely to fire by accident.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <returns>A sentence, or <see langword="null"/> if it is not.</returns>
    public static string? Warn(Chord chord) => chord.IsEmpty ? null : chord.Risk switch
    {
        ChordRisk.None => null,
        ChordRisk.CommonKey => "This key also types. The hotkey goes off whenever you type it, in any program.",
        ChordRisk.ModifierKey => "This key is part of many shortcuts. The hotkey goes off with each of them.",
        ChordRisk.LockKey => "This key also switches its lock on and off.",
        ChordRisk.ClickButton => "This button also clicks. The hotkey goes off with each click.",
        ChordRisk.AltGrCharacter => "On keyboards with an AltGr key, this can type a character. The hotkey goes off then too.",
        _ => "Windows and many programs use this shortcut. It does both.",
    };

    // The physical buttons, whatever the mouse calls them.
    private static string NameOf(HotkeyMouseButton button) => button switch
    {
        HotkeyMouseButton.Left => "Left mouse button",
        HotkeyMouseButton.Right => "Right mouse button",
        HotkeyMouseButton.Middle => "Mouse wheel button",
        HotkeyMouseButton.X1 => "Mouse 4 (back)",
        _ => "Mouse 5 (forward)",
    };

    // Windows has no name for the media keys. The one in the settings file says enough: "VolumeUp".
    private static string NameOf(KeyId key) => KeyDisplayNames.GetName(key) is { } name && !string.IsNullOrWhiteSpace(name)
        ? name
        : string.Concat(key.ToString().Select((letter, index) => index > 0 && char.IsUpper(letter) ? $" {char.ToLowerInvariant(letter)}" : $"{letter}"));
}
