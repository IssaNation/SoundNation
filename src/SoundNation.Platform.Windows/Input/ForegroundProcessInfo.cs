namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// The process that owns the window in front.
/// </summary>
/// <param name="ProcessId">The process ID.</param>
/// <param name="ProcessName">The executable's file name, for example "game.exe", or <see langword="null"/> when it could not be read.</param>
/// <param name="Elevation">Whether the process runs as administrator.</param>
public sealed record ForegroundProcessInfo(uint ProcessId, string? ProcessName, ProcessElevation Elevation)
{
    /// <summary>
    /// Gets a value indicating whether the window in front runs as administrator while this process
    /// does not. Windows' user interface privilege isolation can then keep keyboard and mouse input
    /// from reaching this process while that window is in front, so hotkeys may not fire; the app
    /// should warn.
    /// </summary>
    public bool BlocksHotkeys => Elevation == ProcessElevation.Elevated && !ForegroundProcess.IsCurrentProcessElevated;
}
