using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using SoundNation.Audio;
using SoundNation.Audio.Outputs;
using SoundNation.Audio.Sessions;

namespace SoundNation.Lab;

/// <summary>
/// <c>output show</c> and <c>output try</c>: which device Windows plays to, and whether SoundNation can change it.
/// </summary>
/// <remarks>
/// <c>show</c> only reads. <c>try</c> moves the sound of every program on the PC for two seconds, so it needs a flag that says so,
/// and puts everything back whatever happens: at the end, after a failure, with Ctrl+C and when its window is closed. <see cref="OutputTrial"/>
/// has the rules for that.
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
            output.WriteLine($"  {role,-15} {FindName(enumerator, role)}");
        }
    }

    private static async Task<int> TryAsync(string query, TextWriter output)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var target = LabDevices.Find(enumerator, query, DataFlow.Render);
        output.WriteLine("Now:");
        Show(enumerator, output);
        var only = Environment.GetEnvironmentVariable(WindowsSessions.OnlyVariable);
        var windows = new WindowsOutput(only, output.WriteLine);
        var before = windows.Read();
        using var catalog = new AudioDeviceCatalog();
        var refusal = only is not null ? $"{WindowsSessions.OnlyVariable} is set." : OutputTrial.FindRefusal(target.ID, catalog.Enumerate(), before);
        if (refusal is not null)
        {
            output.WriteLine($"Refused: {refusal} Nothing was changed.");
            return AudioCommands.Refused;
        }

        output.WriteLine($"If this program is ended by force while the sound is on the other device, choose \"{FindName(enumerator, Role.Multimedia)}\" again in the sound settings of Windows.");
        var trial = new OutputTrial(target.ID, before!, windows.Read, windows.Change, () => Thread.Sleep(200));
        using var cancel = new ConsoleCancel();

        // The window is closed, or the user signs out: Windows waits for these before it ends the process.
        using var closed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => trial.Restore());
        using var ended = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => trial.Restore());
        try
        {
            var start = Stopwatch.GetTimestamp();
            trial.Move();
            var called = Stopwatch.GetElapsedTime(start);
            output.WriteLine($"That took {called.TotalMilliseconds:0} ms. Read back at once, Windows {(trial.IsTaken ? "has" : "does NOT have")} the new device for all that had to move:");
            Show(enumerator, output);
            await cancel.DelayAsync(Moved, CancellationToken.None);
        }
        finally
        {
            trial.Restore();
        }

        output.WriteLine("Put back:");
        Show(enumerator, output);
        foreach (var role in trial.ChangedByOthers)
        {
            output.WriteLine($"Somebody else changed the device for {role} meanwhile, so that was left alone.");
        }

        output.WriteLine(trial.IsRestored ? "Everything is as it was." : "NOT everything is as it was. Look at the devices above, and choose them again in the sound settings of Windows if they are wrong.");
        return trial is { IsTaken: true, IsRestored: true } ? 0 : AudioCommands.Failed;
    }

    private static string FindName(MMDeviceEnumerator enumerator, Role role)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device))
        {
            return "none";
        }

        using (device)
        {
            return device.FriendlyName;
        }
    }
}
