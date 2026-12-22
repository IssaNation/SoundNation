using System.ComponentModel;
using System.Diagnostics;
using SoundNation.App.Startup;

namespace SoundNation.App.Shell;

/// <summary>
/// Starts the program again at the very end of <c>Program.Main</c>, if something asked for it.
/// </summary>
/// <remarks>
/// Make it before everything else that <c>Main</c> disposes, so that it is disposed last: the new process then finds the
/// single-instance slot and the settings file free.
/// </remarks>
/// <param name="arguments">The program's arguments.</param>
/// <param name="start">Starts a process; for tests.</param>
internal sealed class RestartRequest(IReadOnlyList<string> arguments, Action<ProcessStartInfo>? start = null) : IDisposable
{
    /// <summary>Gets a value indicating whether the program is to start again.</summary>
    public bool IsRequested { get; private set; }

    /// <summary>
    /// Asks for it. The caller also has to quit the program.
    /// </summary>
    public void Request() => IsRequested = true;

    /// <summary>
    /// Takes the request back.
    /// </summary>
    public void Cancel() => IsRequested = false;

    /// <summary>
    /// Starts the program again if that was asked for.
    /// </summary>
    public void Dispose()
    {
        if (!IsRequested || Environment.ProcessPath is not { } program)
        {
            return;
        }

        IsRequested = false;

        // With a window this time, also if Windows had started it without one: the user is waiting for it.
        var again = new ProcessStartInfo(
            program,
            arguments.Where(argument => !argument.Equals(StartupArguments.MinimizedSwitch, StringComparison.OrdinalIgnoreCase)));
        try
        {
            (start ?? (info => Process.Start(info)?.Dispose()))(again);
        }
        catch (Win32Exception)
        {
            // The user has to start it. What was to happen at the next start still will.
        }
    }
}
