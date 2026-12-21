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
    /// SoundNation does not reserve this chord. Only chords on F1 to F24, the keypad keys other than
    /// Enter, Pause and the media and volume keys can be reserved: Windows tells reserved keys apart
    /// only by virtual key, and every other key shares its virtual key with another key (Enter and
    /// Numpad Enter, Home and Numpad 7) or changes it with the keyboard layout. Mouse buttons and
    /// modifier keys cannot be reserved at all. The chord still works as a normal, watched hotkey.
    /// </summary>
    NotSupported,

    /// <summary>
    /// Windows refused for another reason, or the listener is not running.
    /// </summary>
    Failed,
}
