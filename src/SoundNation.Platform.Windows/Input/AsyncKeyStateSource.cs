using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Reads whether keys and buttons are physically held, from <c>GetAsyncKeyState</c>. It is queried only
/// for keys the matcher already tracks, when a resync is asked for, and for keys a new map binds, when
/// the map changes.
/// </summary>
/// <remarks>
/// <c>GetAsyncKeyState</c> answers "up" when it cannot see the keyboard: on the secure desktop, or when
/// the window in front runs as administrator and SoundNation does not. A resync then releases held
/// actions, which is the safe direction.
/// </remarks>
internal sealed class AsyncKeyStateSource : IKeyStateSource
{
    private const int VirtualKeyLeftButton = 0x01;
    private const int VirtualKeyRightButton = 0x02;
    private const int VirtualKeyMiddleButton = 0x04;
    private const int VirtualKeyXButton1 = 0x05;
    private const int VirtualKeyXButton2 = 0x06;

    public bool IsKeyDown(KeyId key)
    {
        // A keypad digit is down under one of two virtual keys, depending on Num Lock and Shift.
        var virtualKey = VirtualKeyMap.ToVirtualKey(key, VirtualKeyMap.ForegroundLayout());
        var numpadVirtualKey = VirtualKeyMap.ToNumpadVirtualKey(key);
        return (virtualKey != 0 && IsDown((int)virtualKey)) || (numpadVirtualKey != 0 && IsDown((int)numpadVirtualKey));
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

    private static bool IsDown(int virtualKey) => InputNativeMethods.GetAsyncKeyState(virtualKey) < 0;
}
