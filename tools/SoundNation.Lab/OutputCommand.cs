using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using SoundNation.Audio.Outputs;
using SoundNation.Audio.Sessions;
using SoundNation.Core.Outputs;

namespace SoundNation.Lab;

/// <summary>
/// <c>output show</c> and <c>output try</c>: which device Windows plays to, and whether SoundNation can change it.
/// </summary>
/// <remarks>
/// <c>show</c> only reads. <c>try</c> moves the sound of every program on the PC for two seconds, so it needs a flag that says so,
/// and puts everything back whatever happens: at the end, after a failure, with Ctrl+C and when its window is closed.
/// </remarks>
internal static class OutputCommand
{
    private const string Consent = "--yes-move-all-sound";

    private static readonly TimeSpan Moved = TimeSpan.FromSeconds(2);

    public static async Task<int> RunAsync(string[] args, TextWriter output)
    {
        switch (args.FirstOrDefault()?.ToUpperInvariant())
        {
            case "SHOW" when args.Length == 1:
                using (var enumerator = new MMDeviceEnumerator())
                {
                    Show(enumerator, output);
                }

                return 0;
            case "TRY":
                var options = LabArguments.Parse(args[1..], ["--device"], [Consent]);
                var device = options.GetRequired("--device");
                return options.HasFlag(Consent)
                    ? await TryAsync(device, output)
                    : throw new LabUsageException($"This moves the sound of every program on this PC for two seconds. If that is all right now, add {Consent}.");
            default:
                throw new LabUsageException($"output needs 'show' or 'try --device <playback device> {Consent}'.");
        }
    }

    private static void Show(MMDeviceEnumerator enumerator, TextWriter output)
    {
        foreach (var role in new[] { Role.Multimedia, Role.Console, Role.Communications })
        {
            output.WriteLine($"  {role,-15} {Find(enumerator, role).Name}");
        }
    }

    private static async Task<int> TryAsync(string query, TextWriter output)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var target = LabDevices.Find(enumerator, query, DataFlow.Render);
        output.WriteLine("Now:");
        Show(enumerator, output);
        var main = Find(enumerator, Role.Multimedia).Id;
        var before = new OutputDefaults(main, Find(enumerator, Role.Communications).Id);
        if (main is null || main != Find(enumerator, Role.Console).Id)
        {
            output.WriteLine("Refused: the devices for multimedia and console differ, or there is none, and SoundNation could not put that back. Nothing was changed.");
            return AudioCommands.Refused;
        }

        if (OutputSwitch.IsSame(main, target.ID))
        {
            output.WriteLine("Refused: this device is the default already. Nothing was changed.");
            return AudioCommands.Refused;
        }

        var only = Environment.GetEnvironmentVariable(WindowsSessions.OnlyVariable);
        if (only is not null)
        {
            output.WriteLine($"Refused: {WindowsSessions.OnlyVariable} is set. Nothing was changed.");
            return AudioCommands.Refused;
        }

        var windows = new WindowsOutput(only, output.WriteLine);
        var plan = OutputSwitch.Plan(target.ID, before, hearing: null);
        using var cancel = new ConsoleCancel();
        var restoring = new Lock();
        var isMoved = false;
        var isRestored = false;

        // The window is closed, or the user signs out: Windows waits for these before it ends the process.
        using var closed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => Restore());
        using var ended = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Restore());
        bool isTaken;
        try
        {
            var start = Stopwatch.GetTimestamp();
            lock (restoring)
            {
                isMoved = true;
                windows.Change(plan.Target, plan.ChangesMain, plan.ChangesCommunications);
            }

            var called = Stopwatch.GetElapsedTime(start);
            var now = windows.Read();
            isTaken = now is not null
                && OutputSwitch.IsSame(now.Main, target.ID)
                && OutputSwitch.IsSame(now.Communications, plan.ChangesCommunications ? target.ID : before.Communications);
            output.WriteLine($"The call took {called.TotalMilliseconds:0} ms. Read back at once, Windows {(isTaken ? "has" : "does NOT have")} the new device:");
            Show(enumerator, output);
            await cancel.DelayAsync(Moved, CancellationToken.None);
        }
        finally
        {
            Restore();
        }

        output.WriteLine("Put back:");
        Show(enumerator, output);
        output.WriteLine(isRestored ? "Everything is as it was." : "NOT everything is as it was. Choose the devices above again in the sound settings of Windows.");
        return isTaken && isRestored ? 0 : AudioCommands.Failed;

        void Restore()
        {
            lock (restoring)
            {
                if (isMoved)
                {
                    isMoved = false;
                    windows.Change(main, main: true, communications: plan.ChangesCommunications);
                    isRestored = windows.Read() == before;
                }
            }
        }
    }

    private static (string? Id, string Name) Find(MMDeviceEnumerator enumerator, Role role)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device))
        {
            return (null, "none");
        }

        using (device)
        {
            return (device.ID, device.FriendlyName);
        }
    }
}
