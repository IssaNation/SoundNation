namespace SoundNation.Core.Hotkeys;

/// <summary>
/// Why a chord is likely to fire when the user did not mean it to. SoundNation watches keys without
/// taking them away from other apps, so a risky chord still works but also fires during ordinary
/// typing or clicking; the UI warns about it.
/// </summary>
public enum ChordRisk
{
    /// <summary>
    /// Nothing unusual.
    /// </summary>
    None = 0,

    /// <summary>
    /// A key pressed all the time while typing or playing: a letter, digit, punctuation, Space, Enter,
    /// Tab, Backspace or Escape, with no modifier other than Shift.
    /// </summary>
    CommonKey,

    /// <summary>
    /// The key is itself a modifier, so the chord also fires at the start of every shortcut that uses it.
    /// </summary>
    ModifierKey,

    /// <summary>
    /// Caps Lock, Num Lock or Scroll Lock: pressing the chord also toggles the lock.
    /// </summary>
    LockKey,

    /// <summary>
    /// The left or right mouse button, which fires on ordinary clicks made with the same modifier held.
    /// </summary>
    ClickButton,

    /// <summary>
    /// A shortcut that Windows or most apps already use, such as Ctrl+C, Alt+Tab or any Windows-key
    /// shortcut. Both actions happen.
    /// </summary>
    CommonShortcut,

    /// <summary>
    /// Ctrl+Alt with a letter, digit or punctuation key. Many keyboard layouts, such as German, French
    /// and Polish, type characters like @ and € with AltGr, which Windows reports as Ctrl+Alt, so the
    /// chord also fires while typing them.
    /// </summary>
    AltGrCharacter,
}
