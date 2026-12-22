using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.Diagnostics;

/// <summary>
/// Writes to the log how the devices, the sound and the library are doing while the app runs.
/// </summary>
internal sealed class SessionLog : IDisposable
{
    /// <summary>The shortest time between two lines about gaps in the sound.</summary>
    internal static readonly TimeSpan GlitchInterval = TimeSpan.FromMinutes(1);

    private readonly AppLog _log;
    private readonly IAudioEngine _engine;
    private readonly SoundSession _session;
    private readonly ITimer _timer;

    // Only the engine's events touch it, and they come one at a time.
    private readonly Dictionary<EndpointRole, (EndpointState State, EndpointProblem Problem, int HResult)> _lastStatus = [];
    private readonly Lock _glitchGate = new();
    private long _lastGlitches;
    private bool _hasLibrary;

    /// <remarks>Created and disposed on the UI thread.</remarks>
    public SessionLog(AppLog log, IAudioEngine engine, SoundSession session, TimeProvider clock)
    {
        _log = log;
        _engine = engine;
        _session = session;
        engine.EndpointStatusChanged += OnStatusChanged;
        session.StateChanged += OnSessionChanged;
        _timer = clock.CreateTimer(_ => WriteGlitches(), null, GlitchInterval, GlitchInterval);
    }

    public void Dispose()
    {
        _engine.EndpointStatusChanged -= OnStatusChanged;
        _session.StateChanged -= OnSessionChanged;
        _timer.Dispose();
        WriteGlitches();
    }

    private void OnStatusChanged(object? sender, EndpointStatus status)
    {
        // A device that stays away is tried again and again; that is one event, not one for each time.
        var now = (status.State, status.Problem, status.HResult);
        if (status.State != EndpointState.Opening && (!_lastStatus.TryGetValue(status.Role, out var last) || last != now))
        {
            _lastStatus[status.Role] = now;
            _log.Write($"Device {status.Role}: {DiagnosticsReport.Describe(status)}.");
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!_hasLibrary && _session is { State: SessionState.Ready, Library: { } library })
        {
            _hasLibrary = true;
            _log.Write(
                $"Library ready: {library.Snapshot.Sounds.Length} sounds, {library.Snapshot.Boards.Length} boards, {library.OpenReport.Outcome}, read-only: {library.ReadOnlyReason}.");
        }
    }

    /// <summary>
    /// Writes the number of gaps in the sound, if there were new ones. Called once a minute.
    /// </summary>
    internal void WriteGlitches()
    {
        lock (_glitchGate)
        {
            var glitches = _engine.GlitchCount;
            if (glitches > _lastGlitches)
            {
                _log.Write($"Gaps in the sound: {glitches}, {glitches - _lastGlitches} of them new.");
            }

            _lastGlitches = glitches;
        }
    }
}
