using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace SoundNation.Lab;

/// <summary>
/// Makes sure no other program is recording from a capture endpoint before and while a test sends
/// audio into it. A tone fed into a virtual cable or a virtual microphone reaches whoever records
/// from it, and people in a voice call would hear it, so the test checks the endpoint's audio
/// sessions (IAudioSessionManager2) and refuses to start, or stops, if another process is capturing.
/// </summary>
/// <remarks>
/// Read-only: it lists sessions and never changes their volume, mute or routing.
/// </remarks>
internal sealed class CaptureSessionGuard : IDisposable
{
    // Short, so that a call that starts during a test hears at most a fraction of a second of tone.
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);

    private readonly IReadOnlyList<(string Id, string Name)> _devices;
    private readonly Action<string> _onTripped;
    private readonly CancellationTokenSource _stop = new();
    private Task? _watch;

    public CaptureSessionGuard(IReadOnlyList<(string Id, string Name)> devices, Action<string> onTripped)
    {
        _devices = devices;
        _onTripped = onTripped;
    }

    public IReadOnlyList<(string Id, string Name)> Devices => _devices;

    /// <summary>
    /// Lists every capture session on the endpoint, with the owning process.
    /// </summary>
    public static List<CaptureSessionInfo> ListSessions(MMDeviceEnumerator enumerator, string deviceId)
    {
        var result = new List<CaptureSessionInfo>();
        using var device = enumerator.GetDevice(deviceId);
        using var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            var processId = TryGetProcessId(session);
            result.Add(new CaptureSessionInfo(processId, ProcessName(processId), session.State, session.IsSystemSoundsSession));
        }

        return result;
    }

    /// <summary>
    /// Lists the active capture sessions that belong to another process. A session whose process
    /// cannot be identified counts as foreign.
    /// </summary>
    public static List<CaptureSessionInfo> FindForeignActiveSessions(MMDeviceEnumerator enumerator, string deviceId)
    {
        var ownProcessId = (uint)Environment.ProcessId;
        return [.. ListSessions(enumerator, deviceId)
            .Where(session => session.State == AudioSessionState.AudioSessionStateActive && session.ProcessId != ownProcessId)];
    }

    /// <summary>
    /// Checks the endpoints once.
    /// </summary>
    /// <returns><see langword="null"/> if all are free, otherwise a description of who is capturing.</returns>
    public static string? Check(IReadOnlyList<(string Id, string Name)> devices)
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var (id, name) in devices)
        {
            var foreign = FindForeignActiveSessions(enumerator, id);
            if (foreign.Count > 0)
            {
                return $"another program is recording from '{name}': {string.Join(", ", foreign)}";
            }
        }

        return null;
    }

    /// <summary>Re-checks four times a second on a background thread until disposed.</summary>
    public void StartWatching()
    {
        if (_devices.Count == 0)
        {
            return;
        }

        _watch = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(CheckInterval);
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                string? reason;
                try
                {
                    reason = Check(_devices);
                }
                catch (Exception exception)
                {
                    // Fail closed: a check that cannot run must stop the test, not end the watch.
                    reason = $"the capture sessions could not be checked ({exception.GetType().Name}: {exception.Message})";
                }

                if (reason is not null)
                {
                    _onTripped(reason);
                    return;
                }
            }
        });
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _watch?.Wait();
        }
        catch (AggregateException exception) when (exception.InnerExceptions.All(inner => inner is OperationCanceledException))
        {
        }

        _stop.Dispose();
    }

    private static uint TryGetProcessId(AudioSessionControl session)
    {
        try
        {
            return session.GetProcessID;
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
            return 0;
        }
    }

    private static string ProcessName(uint processId)
    {
        if (processId == 0)
        {
            return "unknown";
        }

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return "exited";
        }
    }
}
