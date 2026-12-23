using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Finds the process behind the window in front and whether it runs as administrator, so the app can
/// warn that hotkeys may not reach a game started as administrator.
/// </summary>
/// <remarks>
/// Read-only: it opens the process with the least access Windows offers
/// (<c>PROCESS_QUERY_LIMITED_INFORMATION</c>) and only queries its name and token.
/// </remarks>
public static unsafe class ForegroundProcess
{
    private const int MaxPathLength = 1024;

    private static readonly Lazy<bool> CurrentProcessElevated = new(ReadCurrentProcessElevation);

    /// <summary>
    /// Gets a value indicating whether this process runs as administrator.
    /// </summary>
    public static bool IsCurrentProcessElevated => CurrentProcessElevated.Value;

    /// <summary>
    /// Describes the process that owns the window in front.
    /// </summary>
    /// <returns>The process, or <see langword="null"/> when no window is in front, as on the lock screen.</returns>
    public static ForegroundProcessInfo? Query()
    {
        var window = InputNativeMethods.GetForegroundWindow();
        if (window == 0)
        {
            return null;
        }

        uint processId;
        _ = InputNativeMethods.GetWindowThreadProcessId(window, &processId);
        return processId == 0 ? null : Describe(processId);
    }

    /// <summary>
    /// Describes a process by ID.
    /// </summary>
    /// <param name="processId">The process ID.</param>
    /// <returns>The process name and elevation, as far as they can be read.</returns>
    public static ForegroundProcessInfo Describe(uint processId)
    {
        using var process = InputNativeMethods.OpenProcess(InputNativeMethods.ProcessQueryLimitedInformation, inheritHandle: false, processId);
        if (process.IsInvalid)
        {
            return new ForegroundProcessInfo(processId, ProcessName: null, ProcessElevation.Unknown);
        }

        return new ForegroundProcessInfo(processId, ReadName(process), ReadElevation(process));
    }

    /// <summary>
    /// Finds a process and its program.
    /// </summary>
    /// <param name="processId">The process ID.</param>
    /// <returns>The process, or <see langword="null"/> if Windows does not say what it runs.</returns>
    internal static ProgramProcess? Find(uint processId)
    {
        using var process = InputNativeMethods.OpenProcess(InputNativeMethods.ProcessQueryLimitedInformation, inheritHandle: false, processId);
        return !process.IsInvalid && ReadPath(process) is { } path ? new(processId, path, ReadStart(process)) : null;
    }

    /// <summary>
    /// Tells whether a process still runs.
    /// </summary>
    /// <param name="found">The process as <see cref="Find"/> gave it.</param>
    internal static bool IsRunning(ProgramProcess found)
    {
        using var process = InputNativeMethods.OpenProcess(InputNativeMethods.ProcessQueryLimitedInformation, inheritHandle: false, found.Id);
        if (process.IsInvalid)
        {
            // A game may begin to protect itself after its start. It is there all the same.
            return Marshal.GetLastPInvokeError() == InputNativeMethods.ErrorAccessDenied;
        }

        // A process that has ended can still be opened while somebody else keeps a handle.
        return InputNativeMethods.GetExitCodeProcess(process, out var exitCode)
            && exitCode == InputNativeMethods.StillActive
            && ReadStart(process) == found.Started
            && string.Equals(ReadPath(process), found.Path, StringComparison.OrdinalIgnoreCase);
    }

    // 0 if Windows does not say.
    private static long ReadStart(SafeProcessHandle process) => InputNativeMethods.GetProcessTimes(process, out var created, out _, out _, out _) ? created : 0;

    private static string? ReadName(SafeProcessHandle process) => Path.GetFileName(ReadPath(process));

    private static string? ReadPath(SafeProcessHandle process)
    {
        var buffer = stackalloc char[MaxPathLength];
        var length = (uint)MaxPathLength;
        if (!InputNativeMethods.QueryFullProcessImageName(process, 0, buffer, &length))
        {
            return null;
        }

        return new string(buffer, 0, (int)length);
    }

    private static ProcessElevation ReadElevation(SafeProcessHandle process)
    {
        if (!InputNativeMethods.OpenProcessToken(process, InputNativeMethods.TokenQuery, out var token))
        {
            // A standard process may not read an elevated (or SYSTEM) process's token.
            var error = Marshal.GetLastPInvokeError();
            token.Dispose();
            return error == InputNativeMethods.ErrorAccessDenied && !IsCurrentProcessElevated
                ? ProcessElevation.Elevated
                : ProcessElevation.Unknown;
        }

        using (token)
        {
            uint elevated;
            uint returned;
            if (!InputNativeMethods.GetTokenInformation(token, InputNativeMethods.TokenElevation, &elevated, sizeof(uint), &returned))
            {
                return ProcessElevation.Unknown;
            }

            return elevated != 0 ? ProcessElevation.Elevated : ProcessElevation.NotElevated;
        }
    }

    private static bool ReadCurrentProcessElevation()
    {
        using var identity = WindowsIdentity.GetCurrent();
        uint elevated;
        uint returned;
        return InputNativeMethods.GetTokenInformation(identity.AccessToken, InputNativeMethods.TokenElevation, &elevated, sizeof(uint), &returned)
            && elevated != 0;
    }
}
