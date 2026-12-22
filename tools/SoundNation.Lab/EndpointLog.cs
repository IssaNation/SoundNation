using System.Globalization;
using SoundNation.Audio;

namespace SoundNation.Lab;

/// <summary>
/// Prints every change of the engine's devices as it happens, and keeps the outages: how long each
/// device was away, and how soon it ran again once it could be opened.
/// </summary>
internal sealed class EndpointLog
{
    /// <summary>How soon a device must run again after it came back.</summary>
    public static readonly TimeSpan ReopenLimit = TimeSpan.FromSeconds(10);

    private readonly TextWriter _output;
    private readonly Lock _gate = new();
    private readonly Outage?[] _current = new Outage?[3];
    private readonly List<Outage> _outages = [];
    private bool _tracking;

    public EndpointLog(TextWriter output)
    {
        _output = output;
    }

    /// <summary>Raised when a device runs again after an outage. What played only on it has ended.</summary>
    public event Action<EndpointRole>? Recovered;

    /// <summary>Counts from now on every device that stops as an outage. Call it once all devices run.</summary>
    public void TrackOutages()
    {
        lock (_gate)
        {
            _tracking = true;
        }
    }

    /// <summary>Stops counting, before the engine is stopped on purpose.</summary>
    public void StopTracking()
    {
        lock (_gate)
        {
            _tracking = false;
        }
    }

    /// <summary>Takes the engine's status changes, which come one at a time and in order.</summary>
    public void Add(EndpointStatus status)
    {
        _output.WriteLine($"  {status.Since.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {Name(status.Role),-10} {Describe(status)}");

        var recovered = false;
        lock (_gate)
        {
            ref var outage = ref _current[(int)status.Role];
            if (status.State == EndpointState.Running)
            {
                recovered = outage is not null;
                outage?.Returned ??= status.Since;
                outage?.Reopened = status.Since;
                outage = null;
            }
            else if (_tracking && outage is null)
            {
                outage = new Outage(status.Role, status.Problem, status.Since);
                _outages.Add(outage);
            }
            else if (status.State != EndpointState.Waiting)
            {
                // Waiting means that Windows does not offer the device; anything else, that it does again.
                outage?.Returned ??= status.Since;
            }
        }

        if (recovered)
        {
            Recovered?.Invoke(status.Role);
        }
    }

    /// <summary>Prints the outages.</summary>
    /// <returns>The number of outages, and how many of them did not end within <see cref="ReopenLimit"/>.</returns>
    public (int Outages, int NotRecovered) WriteOutages(TextWriter output)
    {
        lock (_gate)
        {
            foreach (var outage in _outages)
            {
                output.WriteLine($"outage      {Name(outage.Role)} ({outage.Problem}): " + outage switch
                {
                    { Reopened: { } reopened, Returned: { } returned } =>
                        $"away for {Seconds(returned - outage.Lost)} s, running again {Seconds(reopened - returned)} s after it came back" +
                        (outage.HasRecovered ? string.Empty : $" (more than {ReopenLimit.TotalSeconds} s)"),
                    { Returned: not null } => "came back but did not run again",
                    _ => "still away at the end",
                });
            }

            return (_outages.Count, _outages.Count(outage => !outage.HasRecovered));
        }
    }

    public static string Name(EndpointRole role) => role switch
    {
        EndpointRole.Me => "me",
        EndpointRole.Others => "others",
        _ => "microphone",
    };

    public static string Describe(EndpointStatus status)
    {
        var text = status.State.ToString();
        if (status.State == EndpointState.Running)
        {
            text += $" at {status.DeviceSampleRate} Hz, {status.DeviceChannelCount} ch (opened {status.Generation}x)";
        }

        if (status.Problem != EndpointProblem.None)
        {
            text += $": {status.Problem}";
        }

        if (status.HResult != 0)
        {
            text += $" 0x{status.HResult:X8}";
        }

        return status.Detail is { } detail ? $"{text} ({detail})" : text;
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture);

    private sealed class Outage(EndpointRole role, EndpointProblem problem, DateTimeOffset lost)
    {
        public EndpointRole Role { get; } = role;

        public EndpointProblem Problem { get; } = problem;

        public DateTimeOffset Lost { get; } = lost;

        public DateTimeOffset? Returned { get; set; }

        public DateTimeOffset? Reopened { get; set; }

        public bool HasRecovered => Reopened - Returned <= ReopenLimit;
    }
}
