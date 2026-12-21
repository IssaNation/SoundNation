namespace SoundNation.Platform.Windows;

/// <summary>
/// The state of the user's Windows session.
/// </summary>
public static class WindowsSession
{
    private const int SmShuttingDown = 0x2000;

    /// <summary>
    /// Gets a value indicating whether the session is ending right now: Windows is shutting down,
    /// restarting or signing the user out. Work that must not be cut off halfway, such as installing
    /// an update, should wait for the next start instead.
    /// </summary>
    public static bool IsEnding => NativeMethods.GetSystemMetrics(SmShuttingDown) != 0;
}
