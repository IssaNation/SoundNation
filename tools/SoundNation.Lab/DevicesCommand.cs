using SoundNation.Audio;

namespace SoundNation.Lab;

/// <summary>
/// Lists the active audio endpoints. Read-only: it uses the same catalog as the app, which
/// reads endpoint properties and never opens a stream.
/// </summary>
internal static class DevicesCommand
{
    public static int Run(TextWriter output)
    {
        using var catalog = new AudioDeviceCatalog();
        var endpoints = catalog.Enumerate();

        Write(output, "Playback (render)", endpoints.Where(endpoint => endpoint.Direction == AudioDeviceDirection.Render).ToList());
        output.WriteLine();
        Write(output, "Recording (capture)", endpoints.Where(endpoint => endpoint.Direction == AudioDeviceDirection.Capture).ToList());

        if (endpoints.Count == 0)
        {
            output.WriteLine();
            output.WriteLine("No active endpoints. Either none are connected or the Windows Audio service is not running.");
        }

        return LabCommandLine.Success;
    }

    private static void Write(TextWriter output, string heading, List<AudioDeviceInfo> endpoints)
    {
        output.WriteLine($"{heading} endpoints: {endpoints.Count}");
        foreach (var endpoint in endpoints)
        {
            output.WriteLine($"  {endpoint.Name}");
            output.WriteLine($"    device: {endpoint.DeviceName ?? "not reported"}");
            output.WriteLine($"    id:     {endpoint.Id}");
            output.WriteLine($"    format: {FormatOf(endpoint)}");
        }
    }

    private static string FormatOf(AudioDeviceInfo endpoint) =>
        endpoint.SampleRate == 0
            ? "not reported"
            : $"{endpoint.SampleRate} Hz, {endpoint.ChannelCount} channel{(endpoint.ChannelCount == 1 ? string.Empty : "s")} (shared mode)";
}
