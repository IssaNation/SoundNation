using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// A key or mouse button event read from Raw Input, with the details Raw Input adds.
/// </summary>
/// <remarks>
/// Raw Input does not say whether an event was typed on a device or injected by a program such as
/// <c>SendInput</c>. <see cref="Device"/> is zero for most injected input, but that is a hint, not proof.
/// </remarks>
public readonly struct RawInputEvent
{
    /// <summary>
    /// Creates a raw input event.
    /// </summary>
    /// <param name="input">The key or button event.</param>
    /// <param name="device">The Raw Input device handle, or zero.</param>
    /// <param name="extraInformation">The device-specific extra information.</param>
    /// <param name="isReservedHotkey">Whether the event stands for the swallowed press of a reserved chord.</param>
    public RawInputEvent(InputEvent input, nint device, uint extraInformation, bool isReservedHotkey = false)
    {
        Input = input;
        Device = device;
        ExtraInformation = extraInformation;
        IsReservedHotkey = isReservedHotkey;
    }

    /// <summary>
    /// Gets the key or button event, ready for <see cref="HotkeyMatcher.Process"/>.
    /// </summary>
    public InputEvent Input { get; }

    /// <summary>
    /// Gets the Raw Input handle of the device the event came from, or zero when Windows names none,
    /// as for most input injected by programs.
    /// </summary>
    public nint Device { get; }

    /// <summary>
    /// Gets the device-specific extra information. For input injected with <c>SendInput</c> it is the
    /// low 32 bits of the injector's <c>dwExtraInfo</c>.
    /// </summary>
    public uint ExtraInformation { get; }

    /// <summary>
    /// Gets a value indicating whether this is the press of a reserved chord. Windows swallows that
    /// press before Raw Input sees it, so the listener makes this event from Windows' hotkey message.
    /// </summary>
    public bool IsReservedHotkey { get; }
}
