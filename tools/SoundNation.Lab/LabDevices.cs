using NAudio.CoreAudioApi;

namespace SoundNation.Lab;

/// <summary>
/// Finds the endpoint a command-line argument names. There is deliberately no default device: a
/// test that plays or records must name every device it touches.
/// </summary>
internal static class LabDevices
{
    /// <summary>
    /// Finds an active endpoint by its ID, its exact name, or a part of its name that matches no other
    /// endpoint of the same direction.
    /// </summary>
    /// <exception cref="LabUsageException">No endpoint or more than one matches.</exception>
    public static MMDevice Find(MMDeviceEnumerator enumerator, string query, DataFlow flow)
    {
        var kind = flow == DataFlow.Render ? "playback" : "recording";
        var all = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();
        try
        {
            var match = all.FirstOrDefault(device => string.Equals(device.ID, query, StringComparison.OrdinalIgnoreCase))
                ?? Single(all.Where(device => string.Equals(device.FriendlyName, query, StringComparison.OrdinalIgnoreCase)).ToList(), query, kind)
                ?? Single(all.Where(device => device.FriendlyName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList(), query, kind)
                ?? throw new LabUsageException($"No active {kind} device matches '{query}'. Run 'SoundNation.Lab devices' to list them.");

            // Keep the match; release the rest.
            all.Remove(match);
            return match;
        }
        finally
        {
            foreach (var device in all)
            {
                device.Dispose();
            }
        }
    }

    private static MMDevice? Single(List<MMDevice> matches, string query, string kind) => matches.Count switch
    {
        0 => null,
        1 => matches[0],
        _ => throw new LabUsageException(
            $"'{query}' matches {matches.Count} {kind} devices: {string.Join(", ", matches.Select(device => $"'{device.FriendlyName}'"))}. Give more of the name or the device ID."),
    };
}
