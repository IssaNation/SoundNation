using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows;

/// <summary>
/// Where the user is on the desktop, in pixels.
/// </summary>
public static class DesktopPoint
{
    private const uint NearestMonitor = 2;

    /// <summary>
    /// Finds the mouse pointer.
    /// </summary>
    /// <returns>Its place, or <see langword="null"/> while Windows does not tell, as on the lock screen.</returns>
    public static (int X, int Y)? OfPointer() => NativeMethods.GetCursorPos(out var point) ? (point.X, point.Y) : null;

    /// <summary>
    /// Finds the screen with the window that is in front.
    /// </summary>
    /// <returns>The middle of that screen, or <see langword="null"/> when no window is in front.</returns>
    public static unsafe (int X, int Y)? OfForegroundScreen()
    {
        var info = new NativeMethods.MONITORINFO { cbSize = (uint)sizeof(NativeMethods.MONITORINFO) };
        return InputNativeMethods.GetForegroundWindow() is not 0 and var window
            && NativeMethods.GetMonitorInfoW(NativeMethods.MonitorFromWindow(window, NearestMonitor), ref info)
            ? ((info.rcMonitor.Left + info.rcMonitor.Right) / 2, (info.rcMonitor.Top + info.rcMonitor.Bottom) / 2)
            : null;
    }
}
