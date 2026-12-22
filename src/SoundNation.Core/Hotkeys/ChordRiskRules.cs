namespace SoundNation.Core.Hotkeys;

/// <summary>
/// Decides the <see cref="ChordRisk"/> of a chord.
/// </summary>
internal static class ChordRiskRules
{
    // Windows reports AltGr as Left Ctrl plus Right Alt.
    private const HotkeyModifiers AltGr = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt;

    private static readonly KeyId CapsLock = new(0x3A, isExtended: false);
    private static readonly KeyId NumLock = new(0x45, isExtended: true);
    private static readonly KeyId ScrollLock = new(0x46, isExtended: false);
    internal static readonly KeyId Escape = new(0x01, isExtended: false);
    private static readonly KeyId Tab = new(0x0F, isExtended: false);
    private static readonly KeyId Space = new(0x39, isExtended: false);
    private static readonly KeyId F4 = new(0x3E, isExtended: false);
    private static readonly KeyId Delete = new(0x53, isExtended: true);

    // Ctrl+A, C, F, S, T, V, W, X, Y and Z, by scan code.
    private static ReadOnlySpan<byte> CtrlLetterShortcuts => [0x1E, 0x2E, 0x21, 0x1F, 0x14, 0x2F, 0x11, 0x2D, 0x15, 0x2C];

    public static ChordRisk Classify(Chord chord)
    {
        if (chord.IsEmpty)
        {
            return ChordRisk.None;
        }

        if (chord.IsMouse)
        {
            return chord.MouseButton is HotkeyMouseButton.Left or HotkeyMouseButton.Right ? ChordRisk.ClickButton : ChordRisk.None;
        }

        var key = chord.Key;
        if (ModifierKeyTable.IsModifierKey(key))
        {
            return ChordRisk.ModifierKey;
        }

        if (key == CapsLock || key == NumLock || key == ScrollLock)
        {
            return ChordRisk.LockKey;
        }

        if ((chord.Modifiers & HotkeyModifiers.Win) != 0 || IsCommonShortcut(key, chord.Modifiers))
        {
            return ChordRisk.CommonShortcut;
        }

        if ((chord.Modifiers & AltGr) == AltGr && IsCharacterKey(key))
        {
            return ChordRisk.AltGrCharacter;
        }

        return (chord.Modifiers & AltGr) == 0 && IsCommonKey(key)
            ? ChordRisk.CommonKey
            : ChordRisk.None;
    }

    // Letters, digits and punctuation of the main block: the keys that type characters.
    private static bool IsCharacterKey(KeyId key) =>
        !key.IsExtended && key.ScanCode switch
        {
            >= 0x02 and <= 0x0D => true,
            >= 0x10 and <= 0x1B => true,
            >= 0x1E and <= 0x29 => true,
            >= 0x2B and <= 0x35 => true,
            0x56 or 0x73 or 0x7D => true,
            _ => false,
        };

    // The character keys, Space, Enter, Tab, Backspace and Escape.
    private static bool IsCommonKey(KeyId key) =>
        IsCharacterKey(key) || (!key.IsExtended && key.ScanCode is 0x01 or 0x0E or 0x0F or 0x1C or 0x39);

    private static bool IsCommonShortcut(KeyId key, HotkeyModifiers modifiers) => modifiers switch
    {
        HotkeyModifiers.Ctrl => (!key.IsExtended && CtrlLetterShortcuts.Contains(key.ScanCode)) || key == Tab || key == Escape,
        HotkeyModifiers.Alt => key == Tab || key == F4 || key == Escape || key == Space,
        HotkeyModifiers.Ctrl | HotkeyModifiers.Shift => key == Escape,
        HotkeyModifiers.Ctrl | HotkeyModifiers.Alt => key == Delete,
        _ => false,
    };
}
