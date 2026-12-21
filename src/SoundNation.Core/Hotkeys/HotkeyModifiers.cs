namespace SoundNation.Core.Hotkeys;

/// <summary>
/// The modifier keys of a <see cref="Chord"/>. The left and right keys count the same: either Ctrl
/// key satisfies <see cref="Ctrl"/>.
/// </summary>
[Flags]
public enum HotkeyModifiers
{
    /// <summary>
    /// No modifier.
    /// </summary>
    None = 0,

    /// <summary>
    /// Either Ctrl key.
    /// </summary>
    Ctrl = 1,

    /// <summary>
    /// Either Alt key.
    /// </summary>
    Alt = 2,

    /// <summary>
    /// Either Shift key.
    /// </summary>
    Shift = 4,

    /// <summary>
    /// Either Windows key. Most Windows-key shortcuts belong to Windows itself.
    /// </summary>
    Win = 8,
}
