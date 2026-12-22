using NAudio.CoreAudioApi;
using SoundNation.Audio;

namespace SoundNation.Lab;

/// <summary>
/// <c>cable-test</c>: the app's route test (<see cref="CableRouteTest"/>) on real devices, under the Lab's guard.
/// It opens the device for others and, if the test may, its recording end; no microphone and nothing at me.
/// </summary>
internal static class CableTestCommand
{
    public static async Task<int> RunAsync(IEnumerable<string> args, TextWriter output, TextWriter error)
    {
        var arguments = LabArguments.Parse(args, ["--others", "--end", "--guard"], [], ["--guard"]);
        IReadOnlyList<AudioDeviceInfo> devices;
        using (var catalog = new AudioDeviceCatalog())
        {
            devices = catalog.Enumerate();
        }

        var others = Find(devices, arguments.GetRequired("--others"), DataFlow.Render);
        var chosenEnd = arguments.GetValue("--end") is { } name ? Find(devices, name, DataFlow.Capture) : null;
        output.WriteLine($"Lab process ID: {Environment.ProcessId}");
        output.WriteLine($"others:     {others.Name} (device: {others.DeviceName ?? "not reported"})");
        if ((chosenEnd ?? KnownCables.FindRecordingEnd(others, devices)) is not { } end)
        {
            output.WriteLine($"Result: {CableRouteOutcome.OtherEndNotFound}. It is not a known cable with one recording end. No device was opened.");
            return AudioCommands.Failed;
        }

        output.WriteLine($"other end:  {end.Name} ({(chosenEnd is null ? "found by itself" : "--end")})");

        // Whoever records one of these could hear the tone.
        var guarded = devices
            .Where(device => device.Direction == AudioDeviceDirection.Capture && KnownCables.IsSameDevice(device, others))
            .Append(end)
            .Concat(arguments.GetValues("--guard").Select(guard => Find(devices, guard, DataFlow.Capture)))
            .DistinctBy(device => device.Id)
            .Select(device => (device.Id, device.Name))
            .ToList();
        foreach (var (_, guardedName) in guarded)
        {
            output.WriteLine($"guarded:    {guardedName}");
        }

        if (CaptureSessionGuard.Check(guarded) is { } refusal)
        {
            error.WriteLine($"Refused: {refusal}. Nothing was played.");
            return AudioCommands.Refused;
        }

        string? tripReason = null;
        using var stop = new CancellationTokenSource();
        await using var engine = new AudioEngine();
        using var guard = new CaptureSessionGuard(guarded, reason =>
        {
            // Silence first; the test then ends and closes the devices.
            engine.SetChannelMuted(EngineChannel.Sounds, true);
            Volatile.Write(ref tripReason, reason);
            stop.Cancel();
        });
        guard.StartWatching();

        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            var log = new EndpointLog(output);
            engine.EndpointStatusChanged += (_, status) => log.Add(status);
            await engine.StartAsync(
                new() { Others = EndpointSelection.Device(others.Id, others.Name), VoiceSource = VoiceSource.None }, stop.Token);
            var result = await new CableRouteTest(engine).RunAsync(others, devices, chosenEnd, stop.Token);
            output.WriteLine($"Result: {result.Outcome}{(result.Problem == EndpointProblem.None ? string.Empty : $" ({result.Problem})")}");
            return result.Outcome == CableRouteOutcome.Heard ? LabCommandLine.Success : AudioCommands.Failed;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            if (Volatile.Read(ref tripReason) is { } reason)
            {
                error.WriteLine($"Stopped: {reason}.");
                return AudioCommands.Refused;
            }

            error.WriteLine("Stopped.");
            return AudioCommands.Failed;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    // By the same rules as the other commands: an ID, a name, or a part of a name that matches one device.
    private static AudioDeviceInfo Find(IReadOnlyList<AudioDeviceInfo> devices, string query, DataFlow flow)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var match = LabDevices.Find(enumerator, query, flow);
        var id = match.ID;
        return devices.FirstOrDefault(device => string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new LabUsageException($"'{query}' has just gone away.");
    }
}
