namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// The outcome of reserving a chord through Windows (<c>RegisterHotKey</c>), so the app in front never sees it.
/// </summary>
public enum HotkeyReservationResult
{
    /// <summary>
    /// The chord is reserved: Windows swallows it before any app sees it.
    /// </summary>
    Reserved = 0,

    /// <summary>
    /// Another app, or Windows itself, has already reserved this chord. It still works as a normal,
    /// watched hotkey; it just is not swallowed.
    /// </summary>
    InUse,

    /// <summary>
    /// Windows cannot reserve this chord: mouse buttons, modifier keys on their own, and keys without
    /// a virtual-key code in the current layout cannot be reserved.
    /// </summary>
    NotSupported,

    /// <summary>
    /// Windows refused for another reason, or the listener is not running.
    /// </summary>
    Failed,
}
