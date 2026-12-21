namespace SoundNation.Core.Hotkeys;

/// <summary>
/// The eight physical modifier keys and the <see cref="HotkeyModifiers"/> flag each one sets.
/// A set of held modifier keys is a byte with one bit per key, in the order of <see cref="Keys"/>.
/// </summary>
internal static class ModifierKeyTable
{
    public const int Count = 8;

    public static readonly KeyId LeftCtrl = new(0x1D, isExtended: false);
    public static readonly KeyId RightCtrl = new(0x1D, isExtended: true);
    public static readonly KeyId LeftShift = new(0x2A, isExtended: false);
    public static readonly KeyId RightShift = new(0x36, isExtended: false);
    public static readonly KeyId LeftAlt = new(0x38, isExtended: false);
    public static readonly KeyId RightAlt = new(0x38, isExtended: true);
    public static readonly KeyId LeftWin = new(0x5B, isExtended: true);
    public static readonly KeyId RightWin = new(0x5C, isExtended: true);

    private const int CtrlBits = 0b0000_0011;
    private const int ShiftBits = 0b0000_1100;
    private const int AltBits = 0b0011_0000;
    private const int WinBits = 0b1100_0000;

    // Declared after the keys it lists: static fields initialize in source order.
    private static readonly KeyId[] AllKeys = [LeftCtrl, RightCtrl, LeftShift, RightShift, LeftAlt, RightAlt, LeftWin, RightWin];

    public static ReadOnlySpan<KeyId> Keys => AllKeys;

    /// <summary>
    /// Gets the bit for <paramref name="key"/> in a held-modifier byte, or 0 when it is not a modifier key.
    /// </summary>
    public static int BitOf(KeyId key)
    {
        if (key == LeftCtrl)
        {
            return 1 << 0;
        }

        if (key == RightCtrl)
        {
            return 1 << 1;
        }

        if (key == LeftShift)
        {
            return 1 << 2;
        }

        if (key == RightShift)
        {
            return 1 << 3;
        }

        if (key == LeftAlt)
        {
            return 1 << 4;
        }

        if (key == RightAlt)
        {
            return 1 << 5;
        }

        if (key == LeftWin)
        {
            return 1 << 6;
        }

        return key == RightWin ? 1 << 7 : 0;
    }

    /// <summary>
    /// Gets the modifiers that a set of held modifier keys satisfies.
    /// </summary>
    public static HotkeyModifiers ToModifiers(int heldBits)
    {
        var modifiers = HotkeyModifiers.None;
        if ((heldBits & CtrlBits) != 0)
        {
            modifiers |= HotkeyModifiers.Ctrl;
        }

        if ((heldBits & AltBits) != 0)
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if ((heldBits & ShiftBits) != 0)
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if ((heldBits & WinBits) != 0)
        {
            modifiers |= HotkeyModifiers.Win;
        }

        return modifiers;
    }

    public static bool IsModifierKey(KeyId key) => BitOf(key) != 0;
}
