using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Converts between keys (scan codes) and Windows virtual-key codes, for the APIs that only take
/// virtual keys: <c>GetAsyncKeyState</c> and <c>RegisterHotKey</c>.
/// </summary>
/// <remarks>
/// Letters and punctuation map through a keyboard layout; <see cref="ToVirtualKey"/> is given the
/// layout of the window in front, which is the one the user is typing with.
/// </remarks>
internal static unsafe class VirtualKeyMap
{
    private const uint VirtualKeyPause = 0x13;
    private const uint VirtualKeyNumpad0 = 0x60;
    private const uint VirtualKeyMultiply = 0x6A;
    private const uint VirtualKeyAdd = 0x6B;
    private const uint VirtualKeySubtract = 0x6D;
    private const uint VirtualKeyDecimal = 0x6E;
    private const uint VirtualKeyDivide = 0x6F;
    private const uint VirtualKeyF1 = 0x70;
    private const uint VirtualKeyF11 = 0x7A;
    private const uint VirtualKeyF12 = 0x7B;
    private const uint VirtualKeyF13 = 0x7C;
    private const uint VirtualKeyF24 = 0x87;
    private const uint VirtualKeyNumLock = 0x90;
    private const uint VirtualKeyVolumeMute = 0xAD;
    private const uint VirtualKeyVolumeDown = 0xAE;
    private const uint VirtualKeyVolumeUp = 0xAF;
    private const uint VirtualKeyMediaNext = 0xB0;
    private const uint VirtualKeyMediaPrevious = 0xB1;
    private const uint VirtualKeyMediaStop = 0xB2;
    private const uint VirtualKeyMediaPlayPause = 0xB3;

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
    /// Gets the virtual key that reserves <paramref name="key"/> through <c>RegisterHotKey</c>, or 0 when
    /// the key cannot be reserved safely.
    /// </summary>
    /// <remarks>
    /// Windows matches a reserved chord by virtual key, and several keys share one: Enter and Numpad
    /// Enter, Home and Numpad 7 (with Num Lock off), Print Screen and SysRq. Letters, digits and
    /// punctuation change virtual key with the layout. Reserving such a key would also swallow another
    /// physical key, whose release never reaches the matcher. So only keys whose virtual key is their own
    /// in every layout can be reserved: F1 to F24, the keypad digits, Decimal, Divide, Multiply, Subtract
    /// and Add, Pause, and the media and volume keys.
    /// </remarks>
    public static uint ToReservableVirtualKey(KeyId key)
    {
        var numpadVirtualKey = ToNumpadVirtualKey(key);
        if (numpadVirtualKey != 0)
        {
            return numpadVirtualKey;
        }

        if (key.IsExtended)
        {
            return key.ScanCode switch
            {
                0x35 => VirtualKeyDivide,
                0x10 => VirtualKeyMediaPrevious,
                0x19 => VirtualKeyMediaNext,
                0x20 => VirtualKeyVolumeMute,
                0x22 => VirtualKeyMediaPlayPause,
                0x24 => VirtualKeyMediaStop,
                0x2E => VirtualKeyVolumeDown,
                0x30 => VirtualKeyVolumeUp,
                _ => 0,
            };
        }

        return key.ScanCode switch
        {
            >= 0x3B and <= 0x44 => VirtualKeyF1 + (uint)(key.ScanCode - 0x3B),
            0x57 => VirtualKeyF11,
            0x58 => VirtualKeyF12,
            >= 0x64 and <= 0x6E => VirtualKeyF13 + (uint)(key.ScanCode - 0x64),
            0x76 => VirtualKeyF24,
            0x37 => VirtualKeyMultiply,
            0x4A => VirtualKeySubtract,
            0x4E => VirtualKeyAdd,
            0x45 => VirtualKeyPause,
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
