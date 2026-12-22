using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Finds out what a chord does in a text box with the keyboard layout that is in use.
/// </summary>
public static unsafe class TypedCharacters
{
    private const int VirtualKeyShift = 0x10;
    private const int VirtualKeyControl = 0x11;
    private const int VirtualKeyMenu = 0x12;
    private const byte Down = 0x80;

    // A dead key, such as an accent, must keep waiting for the letter that the user types after it.
    private const uint DoNotChangeKeyboardState = 1 << 2;

    /// <summary>
    /// Tells whether a chord writes a character. With Ctrl and Alt that depends on the layout: together they are AltGr,
    /// which writes something with some keys of some layouts.
    /// </summary>
    /// <param name="chord">The chord.</param>
    public static bool IsTypedBy(Chord chord)
    {
        if (chord.IsEmpty || chord.IsMouse || chord.Modifiers.HasFlag(HotkeyModifiers.Win))
        {
            return false;
        }

        var layout = VirtualKeyMap.ForegroundLayout();
        var virtualKey = VirtualKeyMap.ToVirtualKey(chord.Key, layout);
        if (virtualKey == 0)
        {
            return false;
        }

        var keys = stackalloc byte[256];
        new Span<byte>(keys, 256).Clear();
        keys[VirtualKeyShift] = chord.Modifiers.HasFlag(HotkeyModifiers.Shift) ? Down : (byte)0;
        keys[VirtualKeyControl] = chord.Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? Down : (byte)0;
        keys[VirtualKeyMenu] = chord.Modifiers.HasFlag(HotkeyModifiers.Alt) ? Down : (byte)0;

        const int Size = 8;
        var text = stackalloc char[Size];
        var count = InputNativeMethods.ToUnicodeEx(virtualKey, (uint)chord.Key.PrefixedScanCode, keys, text, Size, DoNotChangeKeyboardState, layout);
        return count < 0 || (count > 0 && !char.IsControl(text[0]));
    }
}
