using System.Diagnostics;
using System.Runtime.InteropServices;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;

namespace SoundNation.Platform.Windows.Input;

/// <inheritdoc cref="IProgramWatcher"/>
/// <remarks>There is one on a thread at most: it is the one that Windows' event reaches.</remarks>
public sealed unsafe class ProgramWatcher : IProgramWatcher
{
    // Windows shows the desktop, folders and the windows of apps from its store with them.
    private static readonly string[] PartsOfWindows = ["explorer.exe", "applicationframehost.exe"];

    [ThreadStatic]
    private static ProgramWatcher? _current;

    private EventHandler? _foregroundChanged;
    private nint _hook;

    /// <inheritdoc/>
    public event EventHandler? ForegroundChanged
    {
        add
        {
            _foregroundChanged += value;
            if (_foregroundChanged is not null && _hook == 0)
            {
                _current = this;
                _hook = InputNativeMethods.SetWinEventHook(
                    InputNativeMethods.EventSystemForeground, InputNativeMethods.EventSystemForeground, 0, &OnWinEvent, 0, 0, InputNativeMethods.WinEventOutOfContext);
            }
        }

        remove
        {
            _foregroundChanged -= value;
            if (_foregroundChanged is null && _hook != 0)
            {
                _ = InputNativeMethods.UnhookWinEvent(_hook);
                _hook = 0;
            }
        }
    }

    /// <summary>Gets a value indicating whether Windows tells of another window in front now.</summary>
    internal bool IsHooked => _hook != 0;

    /// <inheritdoc/>
    public ProgramInFront? FindInFront()
    {
        var window = InputNativeMethods.GetForegroundWindow();

        // The desktop fills the screen too.
        if (window == 0 || window == InputNativeMethods.GetShellWindow())
        {
            return null;
        }

        var processId = FindProcess(window);
        return ForegroundProcess.FindPath(processId) is { } path ? new(new(processId, path), FillsScreen(window)) : null;
    }

    /// <inheritdoc/>
    public bool IsRunning(ProgramProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return ForegroundProcess.IsRunning(process.Id, process.Path);
    }

    /// <inheritdoc/>
    public ProgramProcess? FindRunning(IReadOnlyCollection<string> fileNames)
    {
        ArgumentNullException.ThrowIfNull(fileNames);

        // One look at all of them, which opens none.
        var processes = Process.GetProcesses();
        try
        {
            return processes
                .Where(process => fileNames.Contains(process.ProcessName + ".exe", StringComparer.OrdinalIgnoreCase))
                .Select(process => ForegroundProcess.FindPath((uint)process.Id) is { } path ? new ProgramProcess((uint)process.Id, path) : null)
                .FirstOrDefault(process => process is not null);
        }
        finally
        {
            Array.ForEach(processes, process => process.Dispose());
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<RunningProgram> FindWithWindow()
    {
        var windows = new List<nint>();
        var handle = GCHandle.Alloc(windows);
        try
        {
            _ = InputNativeMethods.EnumWindows(&OnWindow, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        // This program is left out first: to read the title of its own windows, Windows would have to ask its UI thread.
        return
        [
            .. from window in windows
               let processId = FindProcess(window)
               where processId != 0 && processId != (uint)Environment.ProcessId && IsForTheUser(window)
               group FillsScreen(window) by processId into process
               let path = ForegroundProcess.FindPath(process.Key)
               where path is not null && !string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
               let app = AppSorting.Identify(path, File.Exists)
               where !PartsOfWindows.Contains(app.Key)
               group (app.Path, FillsScreen: process.Any(fills => fills)) by app.Key into app
               let path = app.First().Path
               let channel = AppSorting.Sort(app.Key, path)
               let name = ProgramName.Of(path)
               let isLikelyGame = channel == MixerChannel.Game || (channel is null && app.Any(process => process.FillsScreen))
               orderby isLikelyGame descending, name
               select new RunningProgram(app.Key, name, path, isLikelyGame),
        ];
    }

    internal static bool Covers(InputNativeMethods.RECT window, InputNativeMethods.RECT screen) =>
        window.Left <= screen.Left && window.Top <= screen.Top && window.Right >= screen.Right && window.Bottom >= screen.Bottom;

    private static uint FindProcess(nint window)
    {
        uint processId;
        _ = InputNativeMethods.GetWindowThreadProcessId(window, &processId);
        return processId;
    }

    // A window with a title bar is only maximized, also if the taskbar hides itself.
    private static bool FillsScreen(nint window)
    {
        var info = new InputNativeMethods.MONITORINFO { Size = (uint)sizeof(InputNativeMethods.MONITORINFO) };
        return (InputNativeMethods.GetWindowLong(window, InputNativeMethods.GwlStyle) & InputNativeMethods.WsCaption) != InputNativeMethods.WsCaption
            && InputNativeMethods.GetWindowRect(window, out var bounds)
            && InputNativeMethods.GetMonitorInfo(InputNativeMethods.MonitorFromWindow(window, InputNativeMethods.MonitorDefaultToNearest), &info)
            && Covers(bounds, info.Monitor);
    }

    // A cloaked window is one that Windows says is visible but does not show, such as that of a store app that rests.
    private static bool IsForTheUser(nint window)
    {
        uint cloaked;
        return InputNativeMethods.IsWindowVisible(window)
            && InputNativeMethods.GetWindowTextLength(window) > 0
            && (InputNativeMethods.DwmGetWindowAttribute(window, InputNativeMethods.DwmwaCloaked, &cloaked, sizeof(uint)) != 0 || cloaked == 0);
    }

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint windows)
    {
        ((List<nint>)GCHandle.FromIntPtr(windows).Target!).Add(window);
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void OnWinEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_current is { } watcher)
        {
            watcher._foregroundChanged?.Invoke(watcher, EventArgs.Empty);
        }
    }
}
