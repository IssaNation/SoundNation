using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>
/// A PC with programs, their user and a SoundNation that can crash at any moment. It checks two promises at every step: nothing gets a value of
/// SoundNation before the journal on the disk explains it, and what the user did elsewhere is not overwritten until they do something here.
/// </summary>
internal sealed class MixerWorld
{
    public const string App = "app.exe";

    // The IDs for which Windows itself does not always remember the last choice. It is still one of the user's, never one of SoundNation's.
    private readonly HashSet<string> _isMixedUp = [];

    // What the user or the program chose, for each session: the last one is what has to be there without SoundNation.
    private readonly Dictionary<string, List<float>> _volumes = [];
    private readonly Dictionary<string, List<float>> _mutes = [];
    private readonly HashSet<(FakeWindows.FakeSession, bool IsMute)> _leftToUser = [];

    // What the user chose in a process that still runs. It has to stay with that one, whatever was chosen in another one of the program.
    private readonly Dictionary<(FakeWindows.FakeSession, bool IsMute), float> _own = [];
    private DateTimeOffset _startedAt;
    private Run? _run;
    private int _points;
    private int _crashAt = int.MaxValue;
    private bool _isCrashDue;

    public MixerWorld()
    {
        Windows = new(Time) { OnSet = OnSet, OnStore = OnStore };
        Journal = new(JournalJsonContext.Default.JournalDocument, Pass);
    }

    public FakeTimeProvider Time { get; } = new();

    /// <summary>Gets what happened so far, to understand a failure.</summary>
    public List<string> History { get; } = [];

    public FakeWindows Windows { get; }

    public FakeJournal<JournalDocument> Journal { get; }

    public MixerWish Wish { get; private set; } = new();

    public MixerSnapshot Snapshot => _run!.Mixer.CreateSnapshot();

    public MixerMeters Meters => _run!.Mixer.ReadMeters();

    /// <summary>Gets or sets a value indicating whether a program was removed from the PC.</summary>
    public bool IsProgramGone { get; set; }

    /// <summary>Gets a value indicating whether SoundNation runs.</summary>
    public bool IsRunning => _run is not null;

    public static MixerWish Level(int percent, bool isMuted = false) => new() { Settings = new MixerSettings().With(App, app => app.With(new MixLevel(percent, isMuted))) };

    /// <summary>
    /// Does something in which SoundNation crashes.
    /// </summary>
    /// <param name="point">Where: before and after everything that it writes there is one place.</param>
    /// <param name="action">What to do. After the crash only what other programs and the user do has an effect.</param>
    /// <returns>Whether it got that far.</returns>
    public bool CrashAt(int point, Action action)
    {
        CrashSoon(point);
        action();
        CrashSoon(int.MaxValue);
        return !_isCrashDue;
    }

    /// <summary>Has SoundNation crash at one of the next things that it writes; see <see cref="CrashAt"/>.</summary>
    public void CrashSoon(int point)
    {
        _isCrashDue = _crashAt > _points && _crashAt < int.MaxValue;
        _points = 0;
        _crashAt = point;
    }

    /// <summary>SoundNation starts.</summary>
    public void Start(MixerWish? wish = null) => Guard(() =>
    {
        History.Add($"SoundNation starts with {Describe(wish ?? Wish)}");
        Wish = wish ?? Wish;
        _leftToUser.Clear();
        _startedAt = Time.GetUtcNow();
        _run = new(this);
        _run.Begin();
    });

    /// <summary>The user moves something in SoundNation.</summary>
    public void Move(MixerWish wish, bool isAtOnce = true) => Guard(() =>
    {
        History.Add($"the user moves to {Describe(wish)}{Late(isAtOnce)}");
        var before = Wish;
        Wish = wish;
        foreach (var session in Windows.Sessions)
        {
            var (old, now) = (before.For(session.Key, session.ProgramPath), wish.For(session.Key, session.ProgramPath));
            if (old.Gain != now.Gain)
            {
                _leftToUser.Remove((session, false));
            }

            if (old.IsMuted != now.IsMuted)
            {
                _leftToUser.Remove((session, true));
            }
        }

        _run?.Mixer.SetWish(wish);
        if (isAtOnce)
        {
            _run?.Pump();
        }
    });

    /// <summary>The user or a program changes something elsewhere.</summary>
    public void SetOutside(FakeWindows.FakeSession session, float? volume = null, bool? isMuted = null, bool isAtOnce = true)
    {
        // Right after the start it is the program's own value, and the levels apply to it.
        var isLate = Time.GetUtcNow() - session.OpenedAt > SessionMixer.StartTime && Time.GetUtcNow() - _startedAt > SessionMixer.StartTime;
        if (volume is { } newVolume)
        {
            Choices(session.Id, isMute: false).Add(newVolume);
            _own[(session, false)] = newVolume;
            if (isLate)
            {
                _leftToUser.Add((session, false));
            }
        }

        if (isMuted is { } newMute)
        {
            Choices(session.Id, isMute: true).Add(newMute ? 1 : 0);
            _own[(session, true)] = newMute ? 1 : 0;
            if (isLate && newMute != session.IsMuted)
            {
                _leftToUser.Add((session, true));
            }
        }

        History.Add($"{session.Key} is set elsewhere to {volume}, {isMuted}{Late(isAtOnce)}");
        Windows.SetOutside(session, volume, isMuted);
        Pump(isAtOnce);
    }

    /// <summary>A program starts to play.</summary>
    public FakeWindows.FakeSession Open(string program = App, string device = "Speakers", bool isAtOnce = true)
    {
        var session = Windows.Open(program, device);
        if (Windows.Sessions.Count(other => other.Id == session.Id) > 1)
        {
            // Two processes have a value each, and Windows remembers the one that was changed last.
            _isMixedUp.Add(session.Id);
        }

        History.Add($"{program} starts with {session.Volume}, {session.IsMuted}{Late(isAtOnce)}");
        Pump(isAtOnce);
        return session;
    }

    public void Close(FakeWindows.FakeSession session, bool isAtOnce = true)
    {
        History.Add($"{session.Key} ends with {session.Volume}, {session.IsMuted}{Late(isAtOnce)}");
        Windows.Close(session);
        Pump(isAtOnce);
    }

    public bool Restore()
    {
        var isDone = false;
        Guard(() =>
        {
            Wish = new();
            _leftToUser.Clear();
            isDone = _run!.Mixer.Restore(Wish);
        });
        return isDone;
    }

    public void Quit() => Guard(() =>
    {
        History.Add("SoundNation quits");
        _run?.Finish();
        End();
    });

    public void Crash()
    {
        History.Add("SoundNation crashes");
        End();
    }

    public void LosePower()
    {
        End();
        Windows.LosePower();
    }

    /// <summary>Lets time pass. Whatever is due happens when it is due.</summary>
    public void Wait(double seconds) => Wait(TimeSpan.FromSeconds(seconds));

    /// <summary>Lets time pass until everything has settled.</summary>
    public void Settle() => Wait(7);

    /// <summary>What Windows remembered for a program from before.</summary>
    public void Remember(float volume, bool isMuted, string program = App, string device = "Speakers")
    {
        var session = Windows.Open(program, device);
        SetOutside(session, volume, isMuted);
        Windows.Close(session);
        _leftToUser.Clear();
    }

    /// <summary>Checks that everything is as the user and the programs left it, now and for the next start of each program.</summary>
    /// <param name="isPowerLost">Whether Windows itself may have forgotten the last changes.</param>
    public void AssertUntouched(bool isPowerLost = false)
    {
        foreach (var session in Windows.Sessions)
        {
            Check(session.Id, (session.Volume, session.IsMuted));
            foreach (var (isMute, now) in new[] { (false, session.Volume), (true, session.IsMuted ? 1 : 0) })
            {
                Assert.True(
                    !_own.TryGetValue((session, isMute), out var own) || Math.Abs(own - now) < SessionMixer.Precision,
                    $"{session.InstanceId} was left at {now} and not at its own {own}.");
            }
        }

        foreach (var id in _volumes.Keys.Union(_mutes.Keys))
        {
            Check(id, Windows.Remembered(id));
        }

        void Check(string id, (float Volume, bool IsMuted) now)
        {
            var (volumes, mutes) = (Choices(id, isMute: false), Choices(id, isMute: true));
            var isAnyRight = isPowerLost || _isMixedUp.Contains(id);
            Assert.True(
                (isAnyRight ? volumes : volumes[^1..]).Contains(now.Volume) && (isAnyRight ? mutes : mutes[^1..]).Contains(now.IsMuted ? 1 : 0),
                $"{id} was left at {now} and not at {volumes[^1]}, {mutes[^1]}.");
        }
    }

    private static string Describe(MixerWish wish) => string.Join(", ", new[] { App, "other.exe", "discord.exe" }.Select(key => $"{key}: {wish.For(key, null)}"));

    private static string Late(bool isAtOnce) => isAtOnce ? "" : " (not seen yet)";

    private void Wait(TimeSpan time)
    {
        var end = Time.GetUtcNow() + time;
        History.Add($"{time.TotalSeconds} s pass");
        Pump(isAtOnce: true);
        while (Time.GetUtcNow() < end)
        {
            var left = end - Time.GetUtcNow();
            var next = _run?.Due is { } due && due < left ? due : left;
            Time.Advance(next < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : next);
            Pump(isAtOnce: true);
        }
    }

    private void Pump(bool isAtOnce)
    {
        if (isAtOnce)
        {
            Guard(() => _run?.Pump());
        }
    }

    private List<float> Choices(string id, bool isMute)
    {
        var choices = isMute ? _mutes : _volumes;
        if (!choices.TryGetValue(id, out var known))
        {
            choices[id] = known = [isMute ? 0 : 1];
        }

        return known;
    }

    // When an app ends, starts, is changed elsewhere and ends again, all within five seconds, Windows forgets the change over what was put
    // back at the first end. While SoundNation runs it prevents that.
    private void OnStore(FakeWindows.FakeSession session)
    {
        if (session.IsAbandoned && session.Volume != Choices(session.Id, isMute: false)[^1])
        {
            _isMixedUp.Add(session.Id);
        }
    }

    // Before and after each write of SoundNation.
    private void Pass()
    {
        if (++_points == _crashAt)
        {
            History.Add("    SoundNation crashes");
            throw new CrashException();
        }
    }

    private void OnSet(FakeWindows.FakeSession session, bool isAfter)
    {
        if (isAfter)
        {
            History.Add($"    SoundNation sets {session.Key} to {session.Volume}, {session.IsMuted}");
        }

        Pass();
        if (!isAfter)
        {
            return;
        }

        Check(isMute: false, session.Volume);
        Check(isMute: true, session.IsMuted ? 1 : 0);

        void Check(bool isMute, float now)
        {
            var before = Choices(session.Id, isMute);
            var isUsers = before.Exists(value => Math.Abs(now - value) < SessionMixer.Precision);
            Assert.True(isUsers || !_leftToUser.Contains((session, isMute)), $"What the user set elsewhere ({before[^1]}) was overwritten with {now}.");
            if (!isUsers)
            {
                var note = Journal.OnDisk.Entries.SingleOrDefault(entry => entry.Id == session.Id)?.Note(isMute);
                Assert.True(note?.Covers(now) == true, $"{now} is not in the journal on the disk.");
                Assert.Contains(note.Before, before);
            }
        }
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (CrashException)
        {
            End();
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
        private readonly MixerWorld _world;
        private readonly Queue<Action> _work = [];

        public Run(MixerWorld world)
        {
            _world = world;
            Mixer = new(new(world.Journal, _ => world.IsProgramGone), world.Wish, world.Time);
        }

        public SessionMixer Mixer { get; }

        public TimeSpan? Due { get; private set; }

        public void Begin()
        {
            _world.Windows.Connect(this).Start();
            Pump();
        }

        public void Pump()
        {
            Work();
            Due = Mixer.Run();
        }

        public void Finish()
        {
            Work();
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

        public void Appeared(IAppSession session) => Mixer.Appeared(session);

        public void Touched(IAppSession session, (float Volume, bool IsMuted) reported) => Mixer.Touched(session, reported);

        public void ActivityChanged(IAppSession session)
        {
        }

        public void Ended(IAppSession session) => Mixer.Ended(session);

        public void SetAccess(bool hasAccess) => Mixer.SetAccess(hasAccess);
    }

    /// <summary>The disk with the journal on it.</summary>
    internal sealed class FakeJournal<TDocument>(JsonTypeInfo<TDocument> type, Action pass) : IJournalFile<TDocument>
        where TDocument : new()
    {
        private string _json = JsonSerializer.Serialize(new(), type);

        public bool CanLoad { get; set; } = true;

        public bool CanSave { get; set; } = true;

        /// <summary>Gets or sets what happens while a save takes its time.</summary>
        public Action WhileSaving { get; set; } = () => { };

        public int SaveCount { get; private set; }

        public bool IsPreviousCopy => false;

        public TDocument OnDisk => JsonSerializer.Deserialize(_json, type)!;

        public TDocument Load() => CanLoad ? OnDisk : throw new IOException();

        public void Save(TDocument document)
        {
            pass();
            if (!CanSave)
            {
                throw new UnauthorizedAccessException();
            }

            _json = JsonSerializer.Serialize(document, type);
            SaveCount++;
            WhileSaving();
            pass();
        }

        public void Dispose()
        {
        }
    }
}
