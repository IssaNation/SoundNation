using NAudio.CoreAudioApi;

namespace SoundNation.Lab;

/// <summary>
/// The commands about sound: <c>audio-check</c>, <c>audio-soak</c>, <c>cable-test</c>, <c>audio-sessions</c>, <c>mixer</c> and <c>output</c>. They
/// take options, unlike the other commands, so they are dispatched before the no-arguments rule.
/// </summary>
internal static class AudioCommands
{
    /// <summary>A check ran and something failed.</summary>
    public const int Failed = 1;

    /// <summary>The guard refused to start, or stopped, because another program records from a guarded device.</summary>
    public const int Refused = 3;

    public static bool TryRun(string[] args, TextWriter output, TextWriter error, out int exitCode)
    {
        Func<string[], TextWriter, TextWriter, Task<int>>? command = args[0].ToUpperInvariant() switch
        {
            "AUDIO-CHECK" => AudioCheckCommand.RunAsync,
            "AUDIO-SOAK" => AudioSoakCommand.RunAsync,
            "CABLE-TEST" => CableTestCommand.RunAsync,
            "MIXER" => (rest, o, _) => MixerCommand.RunAsync(rest, o),
            "OUTPUT" => (rest, o, _) => OutputCommand.RunAsync(rest, o),
            "AUDIO-SESSIONS" => (rest, o, _) => Task.FromResult(ListSessions(rest, o)),
            _ => null,
        };
        if (command is null)
        {
            exitCode = 0;
            return false;
        }

        try
        {
            // The Lab's Main is synchronous; there is no UI context to deadlock on.
            exitCode = command(args[1..], output, error).GetAwaiter().GetResult();
        }
        catch (LabUsageException exception)
        {
            error.WriteLine(exception.Message);
            error.WriteLine("Run 'SoundNation.Lab help' for the options.");
            exitCode = LabCommandLine.UsageError;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // The engine could not open a device, or a library's file failed. What was open is closed already.
            error.WriteLine(exception.Message);
            exitCode = Failed;
        }

        return true;
    }

    private static int ListSessions(string[] args, TextWriter output)
    {
        if (args.Length != 1)
        {
            throw new LabUsageException("audio-sessions takes one recording device.");
        }

        using var enumerator = new MMDeviceEnumerator();
        using var device = LabDevices.Find(enumerator, args[0], DataFlow.Capture);
        var sessions = CaptureSessionGuard.ListSessions(enumerator, device.ID);
        output.WriteLine($"{device.FriendlyName}: {sessions.Count} capture session{(sessions.Count == 1 ? string.Empty : "s")}");
        foreach (var session in sessions)
        {
            output.WriteLine($"  {session}{(session.ProcessId == Environment.ProcessId ? " (this process)" : string.Empty)}");
        }

        var foreign = sessions.Count(session => session.IsActive && session.ProcessId != Environment.ProcessId);
        output.WriteLine(foreign == 0
            ? "No other program is recording from it now."
            : $"{foreign} other program{(foreign == 1 ? " is" : "s are")} recording from it now: do not send test audio into it.");
        return LabCommandLine.Success;
    }
}
