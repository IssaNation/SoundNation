using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Converts between keys (scan codes) and Windows virtual-key codes, for the APIs that only take
/// virtual keys: <c>GetAsyncKeyState</c> and <c>RegisterHotKey</c>.
/// </summary>
/// <remarks>
/// Letters and punctuation map through a keyboard layout; this uses the layout of the window in front,
/// which is the one the user is typing with.
/// </remarks>
internal static unsafe class VirtualKeyMap
{
    private const uint VirtualKeyPause = 0x13;
    private const uint VirtualKeyNumLock = 0x90;
    private const uint VirtualKeyNumpad0 = 0x60;
    private const uint VirtualKeyDecimal = 0x6E;

    private static readonly KeyId Pause = new(0x45, isExtended: false);
    private static readonly KeyId NumLock = new(0x45, isExtended: true);

    /// <summary>
    /// Gets the keyboard layout of the window in front, or of this thread when there is none.
    /// </summary>
    public static nint ForegroundLayout()
    {
        var window = InputNativeMethods.GetForegroundWindow();
        var thread = window == 0 ? 0 : InputNativeMethods.GetWindowThreadProcessId(window, null);
        return InputNativeMethods.GetKeyboardLayout(thread);
    }

    /// <summary>
    /// Gets the virtual key that <paramref name="key"/> produces in <paramref name="layout"/>, with
    /// Num Lock off for the keypad, or 0 when it produces none.
    /// </summary>
    public static uint ToVirtualKey(KeyId key, nint layout)
    {
        // MapVirtualKey confuses these two: they share scan code 0x45.
        if (key == Pause)
        {
            return VirtualKeyPause;
        }

        if (key == NumLock)
        {
            return VirtualKeyNumLock;
        }

        return InputNativeMethods.MapVirtualKeyEx((uint)key.PrefixedScanCode, InputNativeMethods.MapVkVscToVkEx, layout);
    }

    /// <summary>
    /// Gets the virtual key a keypad digit or decimal key produces with Num Lock on, or 0 for any other key.
    /// </summary>
    public static uint ToNumpadVirtualKey(KeyId key)
    {
        if (key.IsExtended)
        {
            return 0;
        }

        return key.ScanCode switch
        {
            0x52 => VirtualKeyNumpad0,
            0x4F => VirtualKeyNumpad0 + 1,
            0x50 => VirtualKeyNumpad0 + 2,
            0x51 => VirtualKeyNumpad0 + 3,
            0x4B => VirtualKeyNumpad0 + 4,
            0x4C => VirtualKeyNumpad0 + 5,
            0x4D => VirtualKeyNumpad0 + 6,
            0x47 => VirtualKeyNumpad0 + 7,
            0x48 => VirtualKeyNumpad0 + 8,
            0x49 => VirtualKeyNumpad0 + 9,
            0x53 => VirtualKeyDecimal,
            _ => 0,
        };
    }

    /// <summary>
    /// Gets the key for a virtual key in this thread's layout, or <see cref="KeyId.None"/>. Used for the
    /// few keys that Raw Input reports without a scan code.
    /// </summary>
    public static KeyId FromVirtualKey(ushort virtualKey)
    {
        var scanCode = InputNativeMethods.MapVirtualKeyEx(virtualKey, InputNativeMethods.MapVkVkToVscEx, InputNativeMethods.GetKeyboardLayout(0));
        var prefix = scanCode >> 8;
        if ((scanCode & 0xFF) == 0 || (prefix != 0 && prefix != 0xE0))
        {
            return KeyId.None;
        }

        return new KeyId((byte)scanCode, isExtended: prefix == 0xE0);
    }
}
