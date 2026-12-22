using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>
/// A PC whose user chooses devices for programs, in Windows and in a SoundNation that can crash at any moment. It checks at every step that no program
/// gets a device of SoundNation before the disk says what the user had chosen, and that what they chose in Windows is not overwritten until they
/// choose something here.
/// </summary>
internal sealed class DeviceWorld
{
    public const string App = "app.exe";
    public const string AppFile = @"C:\Programs\app.exe";

    // Another program of the same app.
    public const string HelperFile = @"C:\Programs\helper.exe";
    public const string OtherFile = @"C:\Programs\other.exe";

    private static readonly AppDeviceRole[] Roles = Enum.GetValues<AppDeviceRole>();

    // The last choice made in Windows for each program, and when. There is none at first.
    private readonly Dictionary<(string Program, AppDeviceRole Role), (string Device, int At)> _chosen = [];

    // When the user last asked for something here that is about a program.
    private readonly Dictionary<string, int> _asked = [];
    private int _order;
    private Run? _run;
    private int _points;
    private int _crashAt = int.MaxValue;

    public DeviceWorld()
    {
        Devices = new()
        {
            OnSet = OnSet,
            OnChanged = Move,
            HasSound = (process, program) => Windows!.Sessions.Any(session => session.ProcessId == process && session.ProgramFile == program),
        };
        Windows = new(Time) { Devices = Devices };
        Journal = new(DeviceJsonContext.Default.DeviceDocument, Pass);
    }

    public FakeTimeProvider Time { get; } = new();

    public FakeWindows Windows { get; }

    public FakeDevices Devices { get; }

    public MixerWorld.FakeJournal<DeviceDocument> Journal { get; }

    /// <summary>Gets what happened so far, to understand a failure.</summary>
    public List<string> History { get; } = [];

    public MixerWish Wish { get; set; } = new();

    /// <summary>Gets or sets a value indicating whether a program was removed from the PC.</summary>
    public bool IsProgramGone { get; set; }

    /// <summary>Gets or sets a value indicating whether programs move to the device that Windows has for them.</summary>
    public bool IsFollowing { get; set; } = true;

    public bool IsRunning => _run is not null;

    public MixerSnapshot Snapshot => _run!.Devices.Complete(_run.Mixer.CreateSnapshot());

    /// <summary>Gets the only app there is.</summary>
    public MixerApp TheApp => Assert.Single(Snapshot.Apps);

    /// <summary>Has SoundNation crash at one of the next things that it writes: before and after each is one place.</summary>
    public void CrashSoon(int point) => (_points, _crashAt) = (0, point);

    /// <summary>SoundNation starts.</summary>
    public void Start() => Guard("SoundNation starts", () =>
    {
        _run = new(this);
        _run.Begin();
    });

    /// <summary>The user chooses a device here.</summary>
    public void Choose(string? device, string key = App) => Guard($"the user chooses '{device}' for {key}", () =>
    {
        Ask(Windows.Sessions.Where(session => session.Key == key));
        _run!.Devices.SetDevice(key, device);
        _run.Pump();
    });

    public bool Restore(bool isLater = true)
    {
        var isDone = false;
        Guard("the user restores", () =>
        {
            Ask(Windows.Sessions);
            isDone = _run!.Devices.Restore(isLater);
            _run.Pump();
        });
        return isDone;
    }

    public bool Keep(string program)
    {
        var isDone = false;
        Guard("the user keeps it", () =>
        {
            isDone = _run!.Devices.Forget(program);
            _run.Pump();
        });
        return isDone;
    }

    public void Look() => Guard("the card opens", () =>
    {
        _run?.Devices.Look(App);
        _run?.Pump();
    });

    /// <summary>The user chooses a device in Windows.</summary>
    public void SetOutside(string program, string device, params AppDeviceRole[] roles)
    {
        History.Add($"{Path.GetFileName(program)} is set in Windows to '{device}'");
        foreach (var role in roles.Length == 0 ? Roles : roles)
        {
            // Whoever chooses what is there already cannot be noticed.
            _chosen[(program, role)] = (device, IsSame(Devices.Stored(program, role), device) ? Chosen(program, role).At : ++_order);
            Devices.SetOutside(program, role, device);
        }
    }

    /// <summary>A program starts to play, on the device that Windows has for it.</summary>
    public FakeWindows.FakeSession Open(string program = AppFile, uint process = 1, bool isAtOnce = true)
    {
        History.Add($"{Path.GetFileName(program)} starts as {process}");
        var session = OpenOn(program, process);
        Pump(isAtOnce);
        return session;
    }

    /// <summary>A process ends with all its sessions.</summary>
    public void Close(uint process, bool isAtOnce = true)
    {
        History.Add($"process {process} ends");
        foreach (var session in Windows.Sessions.Where(session => session.ProcessId == process))
        {
            Windows.Close(session);
        }

        Pump(isAtOnce);
    }

    /// <summary>A device is plugged in or out. The streams on it are no matter here.</summary>
    public void Plug(string device, bool isConnected)
    {
        History.Add($"{device} is {(isConnected ? "" : "not ")}connected");
        _ = isConnected ? Devices.Connected.Add(device) : Devices.Connected.Remove(device);
        Windows.ReportDevices();
        Pump(isAtOnce: true);
    }

    public void Quit() => Guard("SoundNation quits", () =>
    {
        _run?.Finish();
        End();
    });

    public void Crash()
    {
        History.Add("SoundNation crashes");
        End();
    }

    public void Wait(double seconds)
    {
        History.Add($"{seconds} s pass");
        Pump(isAtOnce: true);
        for (var left = TimeSpan.FromSeconds(seconds); left > TimeSpan.Zero; left -= TimeSpan.FromMilliseconds(100))
        {
            Time.Advance(TimeSpan.FromMilliseconds(100));
            Pump(isAtOnce: true);
        }
    }

    /// <summary>Checks that each program has what the user chose for it in Windows, and that nothing is noted any more.</summary>
    public void AssertUntouched()
    {
        foreach (var program in new[] { AppFile, HelperFile, OtherFile })
        {
            foreach (var role in Roles)
            {
                var (now, chosen) = (Devices.Stored(program, role), Chosen(program, role).Device);
                Assert.True(IsSame(now, chosen), $"{program} was left on '{now}' for {role} and not on '{chosen}'.");
            }
        }

        Assert.Empty(Journal.OnDisk.Programs);
    }

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private (string Device, int At) Chosen(string program, AppDeviceRole role) => _chosen.GetValueOrDefault((program, role), ("", 0));

    private void Ask(IEnumerable<FakeWindows.FakeSession> sessions)
    {
        foreach (var session in sessions)
        {
            _asked[session.ProgramFile!] = ++_order;
        }
    }

    private FakeWindows.FakeSession OpenOn(string program, uint process)
    {
        var device = Devices.Stored(program, AppDeviceRole.Multimedia);
        return Windows.Open(Path.GetFileName(program), device.Length == 0 ? "Speakers" : device, program, processId: process, key: program == HelperFile ? App : null);
    }

    // What plays goes on in a session on the new device, and the old one stays without playing.
    private void Move(string program)
    {
        var device = Devices.Stored(program, AppDeviceRole.Multimedia);
        device = device.Length == 0 ? "Speakers" : device;
        foreach (var session in Windows.Sessions.Where(session => IsFollowing && session.ProgramFile == program && session.IsActive && !IsSame(session.DeviceId, device)))
        {
            Windows.SetActive(session, false);
            if (Windows.Sessions.FirstOrDefault(other => other.ProgramFile == program && other.ProcessId == session.ProcessId && IsSame(other.DeviceId, device)) is { } known)
            {
                Windows.SetActive(known, true);
            }
            else
            {
                OpenOn(program, session.ProcessId!.Value);
            }
        }
    }

    private void OnSet(string program, AppDeviceRole role, string device, bool isAfter)
    {
        if (isAfter)
        {
            History.Add($"    SoundNation sets {Path.GetFileName(program)} to '{device}' for {role}");
            var (chosen, at) = Chosen(program, role);
            if (!IsSame(chosen, device))
            {
                Assert.True(_asked.GetValueOrDefault(program) > at, $"The user's choice '{chosen}' was overwritten with '{device}'.");
                var note = Journal.OnDisk.Programs.SingleOrDefault(entry => entry.Program == program)?.Note(role);
                Assert.True(note is not null && IsSame(note.Now, device), $"'{device}' is not noted on the disk.");
                Assert.True(IsSame(note.Before, chosen), $"The disk has '{note.Before}' and not the user's choice '{chosen}'.");
            }
        }

        Pass();
    }

    // Before and after each write of SoundNation.
    private void Pass()
    {
        if (++_points == _crashAt)
        {
            throw new CrashException();
        }
    }

    private void Pump(bool isAtOnce)
    {
        if (isAtOnce)
        {
            Guard(null, () => _run?.Pump());
        }
    }

    private void Guard(string? what, Action action)
    {
        if (what is not null)
        {
            History.Add(what);
        }

        try
        {
            action();
        }
        catch (CrashException)
        {
            Crash();
        }
    }

    private void End()
    {
        _run = null;
        Windows.Disconnect();
    }

    private sealed class CrashException : Exception;

    /// <summary>One run of SoundNation, with the thread's work done by hand.</summary>
    private sealed class Run : ISessionSink
    {
        private readonly DeviceWorld _world;
        private readonly Queue<Action> _work = [];

        public Run(DeviceWorld world)
        {
            _world = world;
            Mixer = new(new(new MixerWorld.FakeJournal<JournalDocument>(JournalJsonContext.Default.JournalDocument, () => { }), _ => false), world.Wish, world.Time);
            Devices = new(new(world.Journal, _ => world.IsProgramGone), Mixer, world.Time);
        }

        public SessionMixer Mixer { get; }

        public DeviceMixer Devices { get; }

        public void Begin()
        {
            var source = _world.Windows.Connect(this);
            Devices.Devices = source.Devices;
            source.Start();
            Pump();
        }

        public void Pump()
        {
            do
            {
                Work();
                Mixer.Run();
                Devices.Run();
            }
            while (_work.Count > 0);
        }

        public void Finish()
        {
            Work();
            Devices.Dispose();
            Mixer.Quit();
        }

        private void Work()
        {
            while (_work.TryDequeue(out var action))
            {
                action();
            }
        }

        public bool TryPost(Action action)
        {
            _work.Enqueue(action);
            return true;
        }

        public void Appeared(IAppSession session)
        {
            Mixer.Appeared(session);
            Devices.Appeared(session);
        }

        public void Touched(IAppSession session, (float Volume, bool IsMuted) reported) => Mixer.Touched(session, reported);

        public void ActivityChanged(IAppSession session)
        {
        }

        public void Ended(IAppSession session) => Mixer.Ended(session);

        public void SetAccess(bool hasAccess) => Devices.DevicesChanged();
    }
}
