namespace SoundNation.Platform.Windows;

/// <summary>
/// What makes a window one that only shows something: it never gets the focus, clicks go to what is behind it, also in
/// another program, and it is neither in the taskbar nor in Alt+Tab.
/// </summary>
public static class PassiveWindow
{
    // Clicks go through to the windows of other programs only with both.
    private const uint Transparent = 0x00000020;
    private const uint Layered = 0x00080000;
    private const uint ToolWindow = 0x00000080;
    private const uint NoActivate = 0x08000000;

    private const uint LayeredAlpha = 0x02;
    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint DoNotActivate = 0x0010;
    private const nint Topmost = -1;

    /// <summary>The extended window styles that it needs, in addition to its other ones.</summary>
    public const uint ExtendedStyles = Transparent | Layered | ToolWindow | NoActivate;

    /// <summary>
    /// Brings the window in front of all others without giving it the focus. Windows draws nothing of it before the first
    /// call after it got <see cref="ExtendedStyles"/>.
    /// </summary>
    /// <param name="window">The window's handle.</param>
    public static void Raise(nint window)
    {
        // Only so that it is drawn at all. What it draws is not see-through.
        _ = NativeMethods.SetLayeredWindowAttributes(window, 0, byte.MaxValue, LayeredAlpha);
        _ = NativeMethods.SetWindowPos(window, Topmost, 0, 0, 0, 0, NoSize | NoMove | DoNotActivate);
    }
}
