using System.Runtime.InteropServices;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Finds the program whose window fills a screen. It only looks at the window in front, and only when it is told to.
/// </summary>
public interface IFullScreenWatcher : IDisposable
{
    /// <summary>Raised when another window has come to the front, while <see cref="IsWatching"/>.</summary>
    event EventHandler? ForegroundChanged;

    /// <summary>Gets or sets a value indicating whether to raise <see cref="ForegroundChanged"/>.</summary>
    bool IsWatching { get; set; }

    /// <summary>Finds the program that fills a screen with the window in front.</summary>
    /// <returns>The path of the program, or <see langword="null"/> if there is none or it cannot be read.</returns>
    string? FindProgram();
}

/// <inheritdoc cref="IFullScreenWatcher"/>
/// <remarks>It is used on one thread, which has a message loop: the UI thread. Windows calls it there.</remarks>
public sealed unsafe class FullScreenWatcher : IFullScreenWatcher
{
    [ThreadStatic]
    private static FullScreenWatcher? _current;

    private nint _hook;

    /// <inheritdoc/>
    public event EventHandler? ForegroundChanged;

    /// <inheritdoc/>
    public bool IsWatching
    {
        get => _hook != 0;
        set
        {
            if (value == IsWatching)
            {
                return;
            }

            if (value)
            {
                _current = this;
                _hook = InputNativeMethods.SetWinEventHook(
                    InputNativeMethods.EventSystemForeground, InputNativeMethods.EventSystemForeground, 0, &OnWinEvent, 0, 0, InputNativeMethods.WinEventOutOfContext);
            }
            else
            {
                _ = InputNativeMethods.UnhookWinEvent(_hook);
                _hook = 0;
            }
        }
    }

    /// <inheritdoc/>
    public string? FindProgram()
    {
        var window = InputNativeMethods.GetForegroundWindow();

        // The desktop fills the screen too.
        if (window == 0 || window == InputNativeMethods.GetShellWindow())
        {
            return null;
        }

        // A window with a title bar is only maximized, also if the taskbar hides itself.
        var info = new InputNativeMethods.MONITORINFO { Size = (uint)sizeof(InputNativeMethods.MONITORINFO) };
        if ((InputNativeMethods.GetWindowLong(window, InputNativeMethods.GwlStyle) & InputNativeMethods.WsCaption) == InputNativeMethods.WsCaption
            || !InputNativeMethods.GetWindowRect(window, out var bounds)
            || !InputNativeMethods.GetMonitorInfo(InputNativeMethods.MonitorFromWindow(window, InputNativeMethods.MonitorDefaultToNearest), &info)
            || !Covers(bounds, info.Monitor))
        {
            return null;
        }

        uint processId;
        _ = InputNativeMethods.GetWindowThreadProcessId(window, &processId);
        return ForegroundProcess.FindPath(processId);
    }

    /// <inheritdoc/>
    public void Dispose() => IsWatching = false;

    internal static bool Covers(InputNativeMethods.RECT window, InputNativeMethods.RECT screen) =>
        window.Left <= screen.Left && window.Top <= screen.Top && window.Right >= screen.Right && window.Bottom >= screen.Bottom;

    [UnmanagedCallersOnly]
    private static void OnWinEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_current is { IsWatching: true } watcher)
        {
            watcher.ForegroundChanged?.Invoke(watcher, EventArgs.Empty);
        }
    }
}
