using System.Runtime.InteropServices;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// Win32 functions, bound with source-generated marshalling so they are Native AOT-safe.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>The value GetThreadPriority returns on failure.</summary>
    public const int ThreadPriorityErrorReturn = int.MaxValue;

    // The pseudo-handle for the calling thread; it never needs closing.
    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll")]
    internal static partial int GetThreadPriority(nint thread);

    /// <summary>Reads the calling thread's priority, to confirm that MMCSS raised it.</summary>
    public static int GetCurrentThreadPriority() => GetThreadPriority(GetCurrentThread());
}
