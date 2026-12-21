using System.Runtime.InteropServices;

namespace SoundNation.Platform.Windows;

/// <summary>
/// The state of the user's Windows session.
/// </summary>
public static partial class WindowsSession
{
    private const int SmShuttingDown = 0x2000;

    /// <summary>
    /// Gets a value indicating whether the session is ending right now: Windows is shutting down,
    /// restarting or signing the user out. Work that must not be cut off halfway, such as installing
    /// an update, should wait for the next start instead.
    /// </summary>
    public static bool IsEnding => GetSystemMetrics(SmShuttingDown) != 0;

    // Kept here rather than in NativeMethods so this file stands alone.
    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
