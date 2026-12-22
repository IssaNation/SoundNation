using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>
/// The part of Windows that the mixer deals with, as it was found to behave: it remembers the volume and the mute of a program's session 5 seconds
/// after the last change or when the program ends, and gives them to the next one with the same ID. A session that has ended can still be set
/// by whoever holds it, and that is remembered too.
/// </summary>
internal sealed class FakeWindows(TimeProvider time)
{
    public static readonly TimeSpan StoreTime = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly List<FakeSession> _sessions = [];
    private readonly Dictionary<string, (float Volume, bool IsMuted)> _remembered = [];
    private readonly List<FakeSession> _unstored = [];
    private ISessionSink? _sink;
    private int _changeCount;
    private int _sessionCount;

    /// <summary>Gets or sets what is called when SoundNation sets a value: before it and after it.</summary>
    public Action<FakeSession, bool> OnSet { get; set; } = (_, _) => { };

    /// <summary>Gets or sets what is called before Windows stores the values of a session.</summary>
    public Action<FakeSession> OnStore { get; set; } = _ => { };

    /// <summary>Gets or sets a value indicating whether somebody else's changes are reported.</summary>
    public bool IsReporting { get; set; } = true;

    /// <summary>Gets or sets what tells whether setting a volume (<see langword="false"/>) or a mute fails, although the session is there.</summary>
    public Func<bool, bool> Refuses { get; set; } = _ => false;

    /// <summary>Gets what has the device of each program, or <see langword="null"/> for a Windows without that.</summary>
    public FakeDevices? Devices { get; init; }

    /// <summary>Gets how often SoundNation set a value.</summary>
    public int SetCount { get; private set; }

    /// <summary>Gets the sessions of running programs.</summary>
    public IReadOnlyList<FakeSession> Sessions
    {
        get
        {
            lock (_lock)
            {
                return [.. _sessions];
            }
        }
    }

    /// <summary>Starts to report to a SoundNation, in place of the one before.</summary>
    public ISessionSource Connect(ISessionSink sink) => new Source(this, sink);

    /// <summary>Ends the connection without a word, as when SoundNation crashes.</summary>
    public void Disconnect()
    {
        lock (_lock)
        {
            _sink = null;
            foreach (var session in _unstored.Except(_sessions))
            {
                session.IsAbandoned = true;
            }
        }
    }

    /// <summary>A program starts to play.</summary>
    public FakeSession Open(
        string program, string device = "Speakers", string? path = null, bool feedsMicrophone = false, bool isActive = true, uint? processId = 1, string? key = null)
    {
        lock (_lock)
        {
            var session = new FakeSession(this, program, device, path ?? $@"C:\Programs\{program}", key ?? program.ToLowerInvariant())
            {
                FeedsMicrophone = feedsMicrophone,
                IsActive = isActive,
                OpenedAt = time.GetUtcNow(),
                ProcessId = processId,
            };
            (session.Volume, session.IsMuted) = Remembered(session.Id);
            _sessions.Add(session);
            Report(sink => sink.Appeared(session));
            return session;
        }
    }

    /// <summary>Gets what a program that starts now gets.</summary>
    public (float Volume, bool IsMuted) Remembered(string id)
    {
        lock (_lock)
        {
            return _remembered.GetValueOrDefault(id, (1, false));
        }
    }

    /// <summary>A program sets its own value, or the user does it in Windows' mixer.</summary>
    public void SetOutside(FakeSession session, float? volume = null, bool? isMuted = null)
    {
        lock (_lock)
        {
            Change(session, volume, isMuted);
            if (IsReporting)
            {
                var reported = (session.Volume, session.IsMuted);
                Report(sink => sink.Touched(session, reported));
            }
        }
    }

    /// <summary>Reports a change of somebody else that was not reported before.</summary>
    public void Report(FakeSession session)
    {
        lock (_lock)
        {
            var reported = (session.Volume, session.IsMuted);
            Report(sink => sink.Touched(session, reported));
        }
    }

    /// <summary>It begins or stops to play.</summary>
    public void SetActive(FakeSession session, bool isActive)
    {
        lock (_lock)
        {
            session.IsActive = isActive;
            Report(sink => sink.ActivityChanged(session));
        }
    }

    /// <summary>A program ends.</summary>
    public void Close(FakeSession session)
    {
        lock (_lock)
        {
            _sessions.Remove(session);
            Store(session);
            Report(sink => sink.Ended(session));
        }
    }

    /// <summary>Devices came or went.</summary>
    public void ReportDevices()
    {
        lock (_lock)
        {
            Report(sink => sink.SetAccess(true));
        }
    }

    /// <summary>A device is unplugged with all that plays on it. Its sessions cannot be reached any more.</summary>
    public void Unplug(string device)
    {
        lock (_lock)
        {
            foreach (var session in _sessions.Where(session => session.DeviceName == device).ToList())
            {
                session.IsReachable = false;
                Close(session);
            }
        }
    }

    /// <summary>The power fails: what Windows did not store yet is lost, and all programs are gone.</summary>
    public void LosePower()
    {
        lock (_lock)
        {
            _sink = null;
            _sessions.Clear();
            foreach (var session in _unstored)
            {
                session.Storing?.Dispose();
            }

            _unstored.Clear();
        }
    }

    private bool Set(FakeSession session, float? volume, bool? isMuted)
    {
        // Not in the lock: a crash is played by an exception.
        OnSet(session, false);
        lock (_lock)
        {
            if (!session.IsReachable || Refuses(isMuted is not null))
            {
                return false;
            }

            Change(session, volume, isMuted);
            SetCount++;
        }

        OnSet(session, true);
        return true;
    }

    private void Change(FakeSession session, float? volume, bool? isMuted)
    {
        session.Volume = volume ?? session.Volume;
        session.IsMuted = isMuted ?? session.IsMuted;
        session.Storing?.Dispose();

        // Time stands still in a test, but what is changed later is stored later.
        session.Storing = time.CreateTimer(_ => Store(session), null, StoreTime + TimeSpan.FromTicks(++_changeCount), Timeout.InfiniteTimeSpan);
        _unstored.Add(session);
    }

    private void Store(FakeSession session)
    {
        lock (_lock)
        {
            if (_unstored.RemoveAll(other => other == session) > 0)
            {
                session.Storing?.Dispose();
                OnStore(session);
                _remembered[session.Id] = (session.Volume, session.IsMuted);
            }
        }
    }

    private void Report(Action<ISessionSink> what)
    {
        if (_sink is { } sink)
        {
            sink.TryPost(() => what(sink));
        }
    }

    private sealed class Source(FakeWindows windows, ISessionSink sink) : ISessionSource
    {
        public IAppDevices? Devices => windows.Devices;

        public void Start()
        {
            IReadOnlyList<FakeSession> present;
            lock (windows._lock)
            {
                windows._sink = sink;
                present = windows.Sessions;
            }

            foreach (var session in present)
            {
                sink.Appeared(session);
            }
        }

        public void Dispose()
        {
            lock (windows._lock)
            {
                windows._sink = windows._sink == sink ? null : windows._sink;
            }
        }
    }

    /// <summary>A session of a program. Its methods are what SoundNation calls.</summary>
    internal sealed class FakeSession(FakeWindows windows, string program, string device, string path, string key) : IAppSession
    {
        public string Id { get; } = $"{device}|{path}";

        public string InstanceId { get; } = $"{device}|{path}|{++windows._sessionCount}";

        public string Key => key;

        public string Name { get; } = Path.GetFileNameWithoutExtension(program);

        public string? ProgramPath => path;

        public string? ProgramFile => path;

        public uint? ProcessId { get; init; }

        public string DeviceId => device;

        public string DeviceName => device;

        public DateTimeOffset OpenedAt { get; init; }

        public bool FeedsMicrophone { get; init; }

        public bool IsActive { get; set; }

        public float Volume { get; set; }

        public bool IsMuted { get; set; }

        public float Peak { get; set; }

        public bool IsReachable { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether the SoundNation that put it back after its end is gone.</summary>
        public bool IsAbandoned { get; set; }

        public bool IsReleased { get; private set; }

        public ITimer? Storing { get; set; }

        public (float Volume, bool IsMuted)? Read()
        {
            lock (windows._lock)
            {
                return IsReachable ? (Volume, IsMuted) : null;
            }
        }

        public bool SetVolume(float volume) => windows.Set(this, volume, null);

        public bool SetMuted(bool isMuted) => windows.Set(this, null, isMuted);

        public float ReadPeak() => Peak;

        public void Release() => IsReleased = true;
    }
}
