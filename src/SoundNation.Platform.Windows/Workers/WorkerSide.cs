using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using static SoundNation.Platform.Windows.Workers.WorkerNativeMethods;

namespace SoundNation.Platform.Windows.Workers;

/// <summary>
/// What a program does that was started as a <see cref="WorkerProcess"/>.
/// </summary>
public static class WorkerSide
{
    /// <summary>
    /// Keeps Windows from showing a message box, whatever goes wrong in this process.
    /// </summary>
    public static void HideErrors() => _ = SetErrorMode(SemFailCriticalErrors | SemNoGpFaultErrorBox | SemNoOpenFileErrorBox);

    /// <summary>
    /// Gives back the rights that the first thread had to load the program. Call it on that thread, and before anything
    /// that is not trusted is read.
    /// </summary>
    /// <exception cref="Win32Exception">It still has them.</exception>
    public static void GiveBackRights()
    {
        if (!RevertToSelf())
        {
            throw new Win32Exception();
        }
    }

    /// <summary>
    /// Opens a file that the other process has shared.
    /// </summary>
    /// <param name="handle">What <see cref="WorkerProcess.Share"/> returned.</param>
    /// <returns>The file, read-only.</returns>
    public static Stream OpenShared(long handle) => new FileStream(new SafeFileHandle((nint)handle, ownsHandle: true), FileAccess.Read);
}
