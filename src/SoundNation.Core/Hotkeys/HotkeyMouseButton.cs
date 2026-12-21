namespace SoundNation.Core.Hotkeys;

/// <summary>
/// A physical mouse button. The values are the conventional button numbers, so
/// <see cref="X1"/> is written "Mouse4" in settings.
/// </summary>
public enum HotkeyMouseButton
{
    /// <summary>
    /// No mouse button.
    /// </summary>
    None = 0,

    /// <summary>
    /// The left button ("Mouse1"). A chord can use it only together with a modifier.
    /// </summary>
    Left = 1,

    /// <summary>
    /// The right button ("Mouse2"). A chord can use it only together with a modifier.
    /// </summary>
    Right = 2,

    /// <summary>
    /// The middle button or wheel click ("Mouse3").
    /// </summary>
    Middle = 3,

    /// <summary>
    /// The first side button, usually Back ("Mouse4").
    /// </summary>
    X1 = 4,

    /// <summary>
    /// The second side button, usually Forward ("Mouse5").
    /// </summary>
    X2 = 5,
}
