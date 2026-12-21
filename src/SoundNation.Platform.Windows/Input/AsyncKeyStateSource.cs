using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Reads whether keys and buttons are physically held, from <c>GetAsyncKeyState</c>. It is queried only
/// for keys the matcher already tracks, when a resync is asked for, and for keys a new map binds, when
/// the map changes.
/// </summary>
/// <remarks>
/// <para>
/// <c>GetAsyncKeyState</c> takes a virtual key, and several keys share one: Enter and Numpad Enter,
/// Up and Numpad 8 with Num Lock off, Home and Numpad 7. <see cref="IsKeyDown"/> answers "down" when
/// either key is down; for a resync, that at worst keeps an action pressed until a later resync.
/// <see cref="IsKeyDownUnambiguously"/> answers only for the keys that can be reserved, whose virtual
/// key is their own in every layout (<see cref="VirtualKeyMap.ToReservableVirtualKey"/>), and reads
/// only that virtual key.
/// </para>
/// <para>
/// <c>GetAsyncKeyState</c> answers "up" when it cannot see the keyboard: on the secure desktop, or when
/// the window in front runs as administrator and SoundNation does not. A resync then releases held
/// actions, which is the safe direction.
/// </para>
/// </remarks>
internal sealed class AsyncKeyStateSource : IKeyStateSource
{
    private const int VirtualKeyLeftButton = 0x01;
    private const int VirtualKeyRightButton = 0x02;
    private const int VirtualKeyMiddleButton = 0x04;
    private const int VirtualKeyXButton1 = 0x05;
    private const int VirtualKeyXButton2 = 0x06;

    private readonly Func<int, bool> _isVirtualKeyDown;

    /// <summary>
    /// Creates a source that reads the real state.
    /// </summary>
    public AsyncKeyStateSource()
        : this(static virtualKey => InputNativeMethods.GetAsyncKeyState(virtualKey) < 0)
    {
    }

    /// <summary>
    /// Creates a source that reads the state of each virtual key from <paramref name="isVirtualKeyDown"/>,
    /// for tests.
    /// </summary>
    internal AsyncKeyStateSource(Func<int, bool> isVirtualKeyDown) => _isVirtualKeyDown = isVirtualKeyDown;

    public bool IsKeyDown(KeyId key)
    {
        // A keypad digit is down under one of two virtual keys, depending on Num Lock and Shift.
        var virtualKey = VirtualKeyMap.ToVirtualKey(key, VirtualKeyMap.ForegroundLayout());
        var numpadVirtualKey = VirtualKeyMap.ToNumpadVirtualKey(key);
        return (virtualKey != 0 && IsDown((int)virtualKey)) || (numpadVirtualKey != 0 && IsDown((int)numpadVirtualKey));
    }

    public bool IsKeyDownUnambiguously(KeyId key)
    {
        // Only the keys that can be reserved have a virtual key that no other key and no layout
        // shares. Any other key is not asked about at all.
        var virtualKey = VirtualKeyMap.ToReservableVirtualKey(key);
        return virtualKey != 0 && IsDown((int)virtualKey);
    }

    public bool IsMouseButtonDown(HotkeyMouseButton button) => button switch
    {
        HotkeyMouseButton.Left => IsDown(VirtualKeyLeftButton),
        HotkeyMouseButton.Right => IsDown(VirtualKeyRightButton),
        HotkeyMouseButton.Middle => IsDown(VirtualKeyMiddleButton),
        HotkeyMouseButton.X1 => IsDown(VirtualKeyXButton1),
        HotkeyMouseButton.X2 => IsDown(VirtualKeyXButton2),
        _ => false,
    };

    private bool IsDown(int virtualKey) => _isVirtualKeyDown(virtualKey);
}
