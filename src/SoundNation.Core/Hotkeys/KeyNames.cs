using System.Globalization;

namespace SoundNation.Core.Hotkeys;

/// <summary>
/// The stable key names used in settings files. They name positions on a US keyboard, so they never
/// change with the keyboard layout. The app shows the user's own layout names on screen instead.
/// </summary>
internal static class KeyNames
{
    private const string ScanPrefix = "Scan0x";

    private static readonly string?[] NamesBySlot = new string?[KeyId.SlotCount];

    private static readonly Dictionary<string, KeyId> KeysByName = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, KeyId>.AlternateLookup<ReadOnlySpan<char>> KeysBySpan;

    static KeyNames()
    {
        // Main block.
        Add(0x01, "Escape");
        Add(0x02, "1");
        Add(0x03, "2");
        Add(0x04, "3");
        Add(0x05, "4");
        Add(0x06, "5");
        Add(0x07, "6");
        Add(0x08, "7");
        Add(0x09, "8");
        Add(0x0A, "9");
        Add(0x0B, "0");
        Add(0x0C, "Minus");
        Add(0x0D, "Equal");
        Add(0x0E, "Backspace");
        Add(0x0F, "Tab");
        Add(0x10, "Q");
        Add(0x11, "W");
        Add(0x12, "E");
        Add(0x13, "R");
        Add(0x14, "T");
        Add(0x15, "Y");
        Add(0x16, "U");
        Add(0x17, "I");
        Add(0x18, "O");
        Add(0x19, "P");
        Add(0x1A, "BracketLeft");
        Add(0x1B, "BracketRight");
        Add(0x1C, "Enter");
        Add(0x1D, "LeftCtrl");
        Add(0x1E, "A");
        Add(0x1F, "S");
        Add(0x20, "D");
        Add(0x21, "F");
        Add(0x22, "G");
        Add(0x23, "H");
        Add(0x24, "J");
        Add(0x25, "K");
        Add(0x26, "L");
        Add(0x27, "Semicolon");
        Add(0x28, "Quote");
        Add(0x29, "Backquote");
        Add(0x2A, "LeftShift");
        Add(0x2B, "Backslash");
        Add(0x2C, "Z");
        Add(0x2D, "X");
        Add(0x2E, "C");
        Add(0x2F, "V");
        Add(0x30, "B");
        Add(0x31, "N");
        Add(0x32, "M");
        Add(0x33, "Comma");
        Add(0x34, "Period");
        Add(0x35, "Slash");
        Add(0x36, "RightShift");
        Add(0x38, "LeftAlt");
        Add(0x39, "Space");
        Add(0x3A, "CapsLock");
        Add(0x56, "IntlBackslash");

        // Function keys. F13 to F24 exist on few keyboards but are sent by macro keys and tools.
        Add(0x3B, "F1");
        Add(0x3C, "F2");
        Add(0x3D, "F3");
        Add(0x3E, "F4");
        Add(0x3F, "F5");
        Add(0x40, "F6");
        Add(0x41, "F7");
        Add(0x42, "F8");
        Add(0x43, "F9");
        Add(0x44, "F10");
        Add(0x57, "F11");
        Add(0x58, "F12");
        Add(0x64, "F13");
        Add(0x65, "F14");
        Add(0x66, "F15");
        Add(0x67, "F16");
        Add(0x68, "F17");
        Add(0x69, "F18");
        Add(0x6A, "F19");
        Add(0x6B, "F20");
        Add(0x6C, "F21");
        Add(0x6D, "F22");
        Add(0x6E, "F23");
        Add(0x76, "F24");

        // System keys. Pause and Num Lock share scan code 0x45 and differ by the extended flag.
        Add(0x37, "PrintScreen", extended: true);
        Add(0x54, "SysRq");
        Add(0x46, "ScrollLock");
        Add(0x45, "Pause");
        Add(0x46, "Break", extended: true);

        // Navigation block.
        Add(0x52, "Insert", extended: true);
        Add(0x53, "Delete", extended: true);
        Add(0x47, "Home", extended: true);
        Add(0x4F, "End", extended: true);
        Add(0x49, "PageUp", extended: true);
        Add(0x51, "PageDown", extended: true);
        Add(0x48, "Up", extended: true);
        Add(0x50, "Down", extended: true);
        Add(0x4B, "Left", extended: true);
        Add(0x4D, "Right", extended: true);

        // Right-hand and Windows modifiers, and the context-menu key.
        Add(0x1D, "RightCtrl", extended: true);
        Add(0x38, "RightAlt", extended: true);
        Add(0x5B, "LeftWin", extended: true);
        Add(0x5C, "RightWin", extended: true);
        Add(0x5D, "Menu", extended: true);

        // Numeric keypad. The scan codes do not change with Num Lock, so "Numpad7" is also Home on the keypad.
        Add(0x45, "NumLock", extended: true);
        Add(0x35, "NumpadDivide", extended: true);
        Add(0x37, "NumpadMultiply");
        Add(0x4A, "NumpadSubtract");
        Add(0x4E, "NumpadAdd");
        Add(0x1C, "NumpadEnter", extended: true);
        Add(0x53, "NumpadDecimal");
        Add(0x52, "Numpad0");
        Add(0x4F, "Numpad1");
        Add(0x50, "Numpad2");
        Add(0x51, "Numpad3");
        Add(0x4B, "Numpad4");
        Add(0x4C, "Numpad5");
        Add(0x4D, "Numpad6");
        Add(0x47, "Numpad7");
        Add(0x48, "Numpad8");
        Add(0x49, "Numpad9");
        Add(0x59, "NumpadEqual");
        Add(0x7E, "NumpadComma");

        // Japanese and other international keys.
        Add(0x70, "Kana");
        Add(0x71, "Lang2");
        Add(0x72, "Lang1");
        Add(0x73, "IntlRo");
        Add(0x79, "Convert");
        Add(0x7B, "NonConvert");
        Add(0x7D, "IntlYen");

        // Media and browser keys that keyboards report with scan codes.
        Add(0x10, "MediaPrevious", extended: true);
        Add(0x19, "MediaNext", extended: true);
        Add(0x20, "VolumeMute", extended: true);
        Add(0x21, "LaunchApp2", extended: true);
        Add(0x22, "MediaPlayPause", extended: true);
        Add(0x24, "MediaStop", extended: true);
        Add(0x2E, "VolumeDown", extended: true);
        Add(0x30, "VolumeUp", extended: true);
        Add(0x32, "BrowserHome", extended: true);
        Add(0x5E, "Power", extended: true);
        Add(0x5F, "Sleep", extended: true);
        Add(0x63, "WakeUp", extended: true);
        Add(0x65, "BrowserSearch", extended: true);
        Add(0x66, "BrowserFavorites", extended: true);
        Add(0x67, "BrowserRefresh", extended: true);
        Add(0x68, "BrowserStop", extended: true);
        Add(0x69, "BrowserForward", extended: true);
        Add(0x6A, "BrowserBack", extended: true);
        Add(0x6B, "LaunchApp1", extended: true);
        Add(0x6C, "LaunchMail", extended: true);
        Add(0x6D, "MediaSelect", extended: true);

        KeysBySpan = KeysByName.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public static string Format(KeyId key)
    {
        if (key.IsNone)
        {
            return string.Empty;
        }

        return NamesBySlot[key.Slot]
            ?? ScanPrefix + key.PrefixedScanCode.ToString(key.IsExtended ? "X4" : "X2", CultureInfo.InvariantCulture);
    }

    public static bool TryParse(ReadOnlySpan<char> text, out KeyId key)
    {
        if (KeysBySpan.TryGetValue(text, out key))
        {
            return true;
        }

        return TryParseScanCode(text, out key);
    }

    private static bool TryParseScanCode(ReadOnlySpan<char> text, out KeyId key)
    {
        key = KeyId.None;
        if (!text.StartsWith(ScanPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var digits = text[ScanPrefix.Length..];
        if ((digits.Length != 2 && digits.Length != 4)
            || !int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        var prefix = value >> 8;
        var scanCode = (byte)(value & 0xFF);
        if (scanCode == 0 || (digits.Length == 4 && prefix != 0xE0))
        {
            return false;
        }

        key = new KeyId(scanCode, isExtended: prefix == 0xE0);
        return true;
    }

    private static void Add(byte scanCode, string name, bool extended = false)
    {
        var key = new KeyId(scanCode, extended);
        if (NamesBySlot[key.Slot] is not null)
        {
            throw new InvalidOperationException($"Key {key.PrefixedScanCode:X4} is named twice.");
        }

        NamesBySlot[key.Slot] = name;
        KeysByName.Add(name, key);
    }
}
