using System.Collections.Immutable;

namespace SoundNation.Core.Mixer;

/// <summary>
/// Decides what to write into the volumes of other programs, and what to put back.
/// </summary>
/// <remarks>
/// <para>For each session it knows two values, the volume and the mute, and for each of these what was there without SoundNation (the
/// original) and what is there now. If they differ, the value is SoundNation's, and has a note in the journal that was on
/// the disk before Windows got the value.</para>
/// <para>A value is only written after the user changed something here that affects it, or when its session has just
/// appeared. If something else changes it, that becomes the original, and the value is left alone until the user
/// changes something here again.</para>
/// <para>It has no thread and no timer. Whoever uses it calls it from one thread, and calls <see cref="Run"/> after everything else and
/// when the time it returns has passed.</para>
/// </remarks>
internal sealed class SessionMixer : IDisposable
{
    /// <summary>Volumes closer than this are the same.</summary>
    public const float Precision = 1e-5f;

    /// <summary>The time between two rounds of writing while a fader moves.</summary>
    public static readonly TimeSpan WriteInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// How long to wait after somebody else's change. While two change the same value at once, Windows' events
    /// do not say reliably who set which value, so it is read when things are still.
    /// </summary>
    public static readonly TimeSpan StillTime = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// For how long a new session's changes are the program's own, which sets the volume it has saved. The levels
    /// apply to that. Nobody opens Windows' mixer that fast.
    /// </summary>
    public static readonly TimeSpan StartTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long after a change Windows has surely stored it. It does that after 5 seconds, and until then a program that starts can
    /// get the value before.
    /// </summary>
    public static readonly TimeSpan RememberTime = TimeSpan.FromSeconds(6);

    /// <summary>The time until something is tried again that Windows refused.</summary>
    public static readonly TimeSpan RefusedTime = TimeSpan.FromSeconds(1);

    /// <summary>The time between two tries to use a journal that cannot be read or written.</summary>
    public static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(5);

    private readonly MixerJournal _journal;
    private readonly TimeProvider _time;
    private readonly long _start;
    private readonly List<Session> _sessions = [];

    // Notes about values that no session here accounts for: of a program that has not run since a crash, or
    // whose value could not be put back.
    private readonly HashSet<JournalKey> _unclaimed = [];

    // When Windows has stored the last change of a value, so that its note can be reduced to what is still needed.
    private readonly Dictionary<JournalKey, TimeSpan> _settling = [];

    // What was written into Windows since a note began, if this run made the note. The range of a note also covers values that nobody wrote.
    private readonly Dictionary<JournalKey, HashSet<float>> _written = [];

    // Where the program of each app is. The first one counts for all sessions of the app, so that they are in one channel.
    private readonly Dictionary<string, string> _programs = [];

    private MixerWish _wish;
    private TimeSpan _nextWrite;
    private TimeSpan _nextJournalTry;
    private bool _hasJournalFailed;
    private bool _hasAccess = true;

    // Counts the changes made here and elsewhere, to know which of two came later.
    private long _changes;

    /// <param name="journal">The journal, not loaded yet.</param>
    /// <param name="wish">What the user wants.</param>
    /// <param name="time">The clock.</param>
    public SessionMixer(MixerJournal journal, MixerWish wish, TimeProvider time)
    {
        _journal = journal;
        _wish = wish;
        _time = time;
        _start = time.GetTimestamp();
        LoadJournal();
    }

    /// <summary>Gets or sets a value indicating whether <see cref="CreateSnapshot"/> has something new.</summary>
    public bool IsChanged { get; set; } = true;

    /// <summary>Gets what the user wants.</summary>
    public MixerWish Wish => _wish;

    /// <summary>Gets the sessions that go on.</summary>
    public IEnumerable<IAppSession> Sessions => _sessions.Where(session => !session.IsEnded).Select(session => session.Native);

    private TimeSpan Now => _time.GetElapsedTime(_start);

    /// <summary>Takes a new wish of the user.</summary>
    /// <param name="wish">The wish.</param>
    public void SetWish(MixerWish wish)
    {
        _wish = wish;
        IsChanged = true;
        foreach (var session in _sessions.Where(session => !session.IsEnded))
        {
            foreach (var value in session.Values)
            {
                var want = WantFor(session, value);
                if (want != value.Want)
                {
                    value.Want = want;
                    value.WantedAt = ++_changes;
                    value.IsPending = true;
                    value.IsUnreported = false;
                }
            }
        }
    }

    /// <summary>A session is there, or one that had ended goes on.</summary>
    public void Appeared(IAppSession native)
    {
        if (_sessions.Find(session => session.Native == native) is { } known)
        {
            if (!known.IsEnded)
            {
                return;
            }

            _sessions.Remove(known);
        }

        if (native.Read() is not { } read)
        {
            native.Release();
            return;
        }

        var added = new Session(native) { AppearedAt = Now };
        if (native.ProgramPath is { } program && _programs.TryAdd(native.Key, program) && _sessions.Exists(session => !session.IsEnded && session.Native.Key == native.Key))
        {
            // Until now it was not known where that app is.
            SetWish(_wish);
        }

        _sessions.Add(added);
        foreach (var value in added.Values)
        {
            value.Known = value.Original = value.In(read);
            value.Want = WantFor(added, value);
            value.WantedAt = _changes;
            value.IsPending = true;
        }

        Adopt(added);

        // At once, also while a fader moves: it is about to be heard.
        _nextWrite = Now;
        IsChanged = true;
    }

    /// <summary>Something else set the volume or the mute of a session.</summary>
    /// <param name="native">The session.</param>
    /// <param name="reported">See <see cref="ISessionSink.Touched"/>.</param>
    public void Touched(IAppSession native, (float Volume, bool IsMuted) reported)
    {
        if (Find(native) is { } session)
        {
            // Whoever moves a slider can end where it began. A value that cannot be SoundNation's shows that somebody did.
            foreach (var value in session.Values)
            {
                var seen = value.In(reported);
                value.IsReported |= !IsSame(seen, value.Known) && !IsSame(seen, value.Original) && _journal.Find(session.KeyOf(value))?.Covers(seen) != true;
            }

            session.TouchedAt = ++_changes;
            session.IsStillAt = Now + StillTime;
            Unsettle(session);
            foreach (var value in session.Values.Where(value => value.IsUnreported))
            {
                // This can be the report about a change that was found before it came.
                value.IsUnreported = false;
                value.IsPending = false;
            }
        }
    }

    /// <summary>A session has ended: its originals go back at once, while it can still be reached.</summary>
    public void Ended(IAppSession native)
    {
        if (Find(native) is { } session)
        {
            End(session);
        }
    }

    /// <summary>Tells whether Windows lets the sessions be seen.</summary>
    public void SetAccess(bool hasAccess)
    {
        IsChanged |= hasAccess != _hasAccess;
        _hasAccess = hasAccess;
    }

    /// <summary>
    /// Does everything that is due.
    /// </summary>
    /// <returns>When to come back if nothing else happens, or <see langword="null"/> for never.</returns>
    public TimeSpan? Run()
    {
        var isLoading = !_journal.IsLoaded && Now >= _nextJournalTry;
        foreach (var session in _sessions.Where(session => session.IsStillAt <= Now || (isLoading && !session.IsEnded)).ToList())
        {
            if (session.IsEnded)
            {
                PutBack(session, isQuitting: false, isRetry: true);
            }
            else if (!Observe(session))
            {
                End(session);
            }
        }

        if (isLoading && LoadJournal())
        {
            // Nothing was written until now. Only the journal says which of the values are SoundNation's.
            foreach (var session in _sessions.OrderBy(session => session.IsEnded).ToList())
            {
                Adopt(session);
                if (session.IsEnded)
                {
                    PutBack(session, isQuitting: false);
                }
            }
        }

        if (Now >= _nextWrite)
        {
            Write();
        }

        foreach (var session in _sessions.Where(session => session.ReleaseAt <= Now).ToList())
        {
            _sessions.Remove(session);
            session.Native.Release();
            _journal.RemoveProcess(session.Native);
        }

        foreach (var (key, _) in _settling.Where(due => due.Value <= Now).ToList())
        {
            Settle(key);
        }

        SaveJournal();
        return NextTime();
    }

    /// <summary>
    /// Puts back everything that can be put back, whatever the faders say, at once.
    /// </summary>
    /// <param name="wish">The faders from now on. They change nothing.</param>
    /// <returns>Whether nothing of SoundNation is left.</returns>
    public bool Restore(MixerWish wish)
    {
        SetWish(wish);
        foreach (var session in _sessions.Where(session => !session.IsEnded))
        {
            // Somebody else's change is looked at now instead of a moment later.
            session.IsStillAt = session.IsStillAt is null ? null : Now;
            foreach (var value in session.Values)
            {
                value.IsPending = true;
            }
        }

        _nextWrite = _nextJournalTry = Now;
        Run();
        return _journal.IsLoaded && FindChanges().IsEmpty;
    }

    /// <summary>
    /// Puts back everything for the last time: first in what has ended, then in what runs. Windows stores it by itself.
    /// </summary>
    public void Quit()
    {
        if (_journal.IsLoaded)
        {
            foreach (var session in _sessions.OrderBy(session => !session.IsEnded))
            {
                PutBack(session, isQuitting: true);
            }

            // Whatever succeeded for one process, another one of the program can still have a value that did not go back.
            foreach (var session in _sessions)
            {
                _unclaimed.UnionWith(session.Values.Where(value => value.IsOwned).Select(session.KeyOf));
            }

            NoteProcesses();
            foreach (var key in NotedKeys().Where(key => !_unclaimed.Contains(key)))
            {
                _journal.Replace(key, _journal.Find(key)! with { PutBack = _time.GetUtcNow() });
            }

            _journal.TrySave();
        }

        foreach (var session in _sessions)
        {
            session.Native.Release();
        }

        _sessions.Clear();
    }

    /// <summary>
    /// Says what there is, for the user.
    /// </summary>
    public MixerSnapshot CreateSnapshot()
    {
        var apps = _sessions
            .Where(session => !session.IsEnded && !IsVoice(session.Native))
            .GroupBy(session => session.Native.Key)
            .Select(app =>
            {
                var first = app.First().Native;
                var path = PathOf(app.Key);
                var choice = _wish.Settings.App(app.Key);
                return new MixerApp(
                    app.Key,
                    first.Name,
                    path,
                    _wish.ChannelOf(app.Key, path),
                    choice.Mix,
                    choice.IsLeftAlone,
                    [.. app.Select(session => new MixerSession(session.Native.DeviceName, session.Now, session.Values.Any(value => value.IsOutside), session.Native.IsActive) { DeviceId = session.Native.DeviceId })
                        .OrderBy(session => session.DeviceName, StringComparer.CurrentCultureIgnoreCase)]);
            });
        return new(
            [.. apps.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(app => app.Key, StringComparer.Ordinal)],
            FindChanges(),
            _hasJournalFailed ? MixerProblem.NoJournal : _hasAccess ? MixerProblem.None : MixerProblem.NoAccess);
    }

    /// <summary>Reads how loud the apps are now. Those that do not play are not asked.</summary>
    public MixerMeters ReadMeters()
    {
        var channels = new float[Enum.GetValues<MixerChannel>().Length];
        var apps = ImmutableDictionary.CreateBuilder<string, float>();
        foreach (var session in _sessions.Where(session => !session.IsEnded && session.Mute.Known == 0))
        {
            var native = session.Native;
            var peak = native.IsActive && !IsVoice(native) ? native.ReadPeak() * session.Volume.Known : 0;
            if (peak <= 0)
            {
                continue;
            }

            apps[native.Key] = Math.Max(apps.GetValueOrDefault(native.Key), peak);
            ref var channel = ref channels[(int)_wish.ChannelOf(native.Key, PathOf(native.Key))];
            channel = Math.Max(channel, peak);
        }

        return new([.. channels], apps.ToImmutable());
    }

    /// <summary>Tells whether what a session plays is what others hear of somebody.</summary>
    /// <param name="native">The session.</param>
    public bool IsVoice(IAppSession native) =>
        native.FeedsMicrophone || string.Equals(native.DeviceId, _wish.OthersDeviceId, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public void Dispose() => _journal.Dispose();

    private static bool IsSame(float left, float right) => Math.Abs(left - right) < Precision;

    private Session? Find(IAppSession native) => _sessions.Find(session => session.Native == native && !session.IsEnded);

    private string? PathOf(string key) => _programs.GetValueOrDefault(key);

    private float WantFor(Session session, Value value)
    {
        var (gain, isMuted) = IsVoice(session.Native) ? (1, false) : _wish.For(session.Native.Key, PathOf(session.Native.Key));
        return value.IsMute ? (isMuted ? 1 : 0) : gain;
    }

    private bool LoadJournal()
    {
        var isLoaded = _journal.TryLoad();
        _nextJournalTry = isLoaded ? Now : Now + RetryTime;
        SetJournalFailed(!isLoaded);
        foreach (var key in NotedKeys())
        {
            var note = _journal.Find(key)!;
            if (note.PutBack is { } time)
            {
                // It explains what a program gets in the first seconds after that. Later such a value is somebody's choice. Seen from
                // the start of this run, since a journal that could be read only now is about the programs that were there then, too.
                var age = _time.GetUtcNow() - Now - time;
                if (age >= TimeSpan.Zero && age < RememberTime)
                {
                    _journal.Replace(key, note with { PutBack = null });
                    _settling[key] = Now + RememberTime;
                }
                else
                {
                    _journal.Replace(key, null);
                }
            }
            else
            {
                _unclaimed.Add(key);
            }
        }

        return _journal.IsLoaded;
    }

    private List<JournalKey> NotedKeys() =>
        [.. _journal.Entries.SelectMany(entry => new JournalKey[] { new(entry.Id, IsMute: false), new(entry.Id, IsMute: true) }).Where(key => _journal.Find(key) is not null)];

    // Two processes of a program share the notes, but can have had different values before.
    private void NoteProcesses()
    {
        foreach (var entry in _journal.Entries.ToList())
        {
            NoteProcesses(entry, entry.Processes);
        }
    }

    // Adds those that run to the ones that are noted, unless the notes are right for all of them.
    private void NoteProcesses(JournalEntry entry, ImmutableDictionary<string, ProcessValues>? processes)
    {
        var running = _sessions.Where(session => !session.IsEnded && session.Native.Id == entry.Id).ToList();
        if (processes is not null || running.Exists(session => session.Values.Any(value => entry.Note(value.IsMute) is { } note && !IsSame(note.Before, value.Original))))
        {
            processes ??= ImmutableDictionary<string, ProcessValues>.Empty;
            processes = running.Aggregate(processes, (all, session) => all.SetItem(session.Native.InstanceId, new(session.Volume.Original, session.Mute.Original != 0)));
        }

        _journal.SetProcesses(entry.Id, processes);
    }

    private void SaveJournal()
    {
        if (_journal.IsLoaded)
        {
            NoteProcesses();
        }

        if (_journal is { IsLoaded: true, IsDirty: true } && Now >= _nextJournalTry)
        {
            TrySaveJournal();
        }
    }

    private bool TrySaveJournal()
    {
        var isSaved = _journal.TrySave();
        _nextJournalTry = isSaved ? Now : Now + RetryTime;
        SetJournalFailed(!isSaved);
        return isSaved;
    }

    private void SetJournalFailed(bool hasFailed)
    {
        IsChanged |= hasFailed != _hasJournalFailed;
        _hasJournalFailed = hasFailed;
    }

    // Finds out whether the values of a session that is new here are SoundNation's, from a run that crashed or a moment ago.
    private void Adopt(Session session)
    {
        var own = _journal.FindProcess(session.Native);
        foreach (var value in session.Values)
        {
            var key = session.KeyOf(value);
            if (_journal.Find(key) is { } note)
            {
                // One that changed while the journal could not be read is somebody's choice, whatever it is.
                if (!value.IsOutside && CanBeOurs(key, note, value.Known))
                {
                    value.Original = own is null ? note.Before : value.In((own.Volume, own.IsMuted));
                    value.IsPending = true;
                }
                else
                {
                    // Somebody chose this one, but Windows may remember another process that ended with SoundNation's. It remembers what
                    // is set last, also if that changes nothing.
                    WriteOne(session, value, value.Known);
                }

                // Not dropped at once if the value is another one: another process of the program may still have one that only
                // the note explains.
                _unclaimed.Remove(key);
                _settling[key] = Now + RememberTime;
            }
        }

        if (!session.IsEnded)
        {
            PassOn(session);
        }
    }

    private bool CanBeOurs(JournalKey key, JournalNote note, float value) =>
        note.Covers(value) && (!_written.TryGetValue(key, out var written) || written.Any(other => IsSame(other, value)));

    // Reads what Windows has, also in between: what waits for something else to be over goes on to do so. A value that is not as it was left was changed by somebody else, who wins. With isLater it is
    // sure that this came after the last change made here.
    private bool Observe(Session session, bool isLater = false)
    {
        session.IsStillAt = session.IsStillAt > Now ? session.IsStillAt : null;
        if (session.Native.Read() is not { } read)
        {
            return false;
        }

        var isChosen = false;
        foreach (var value in session.Values)
        {
            var now = value.In(read);
            if (IsSame(now, value.Known) && !value.IsReported)
            {
                continue;
            }

            value.IsReported = false;

            if (isLater)
            {
                session.TouchedAt = ++_changes;
            }

            value.Known = value.Original = now;
            value.IsOutside = true;
            IsChanged = true;
            if (Now < session.AppearedAt + StartTime)
            {
                value.IsPending = true;
            }
            else if (value.WantedAt < session.TouchedAt)
            {
                value.IsPending = false;
            }
            else
            {
                // It may have come after all, if the report about it is still on its way. That has a moment to arrive.
                value.IsUnreported = true;
                session.IsStillAt = Now + StillTime;
            }

            var key = session.KeyOf(value);
            if (_journal.Find(key) is { } note)
            {
                // Windows may not have stored the change yet. A program that starts with SoundNation's value then gets this one.
                _journal.Replace(key, note with { Before = now });
                Unsettle(session);
            }

            isChosen = true;
        }

        if (isChosen)
        {
            PassOn(session);
        }

        return true;
    }

    // Tells whether Windows has, or still has to store, something of SoundNation for this session. With what others did alone it gets on by
    // itself. Both values count together, since Windows stores both when one is set.
    private bool IsOurs(Session session) => session.Values.Any(value => value.IsOwned || _journal.Find(session.KeyOf(value)) is not null);

    // If the app also ended a moment ago, Windows still has to store what was put back then, and that would replace what was chosen since.
    // Setting one value has it store both.
    private void PassOn(Session session)
    {
        foreach (var ended in _sessions.Where(other => _journal.IsLoaded && other != session && other.IsEnded && other.Native.Id == session.Native.Id && IsOurs(other)))
        {
            foreach (var (from, to) in session.Values.Zip(ended.Values))
            {
                to.Original = from.Original;
                if (to.IsOwned)
                {
                    if (!WriteOne(ended, to, to.Original))
                    {
                        ended.IsStillAt = Now + RefusedTime;
                    }

                    ended.ReleaseAt = Now + RememberTime;
                }
            }
        }
    }

    private void Write()
    {
        // One that somebody else has just touched waits until that is over.
        var sessions = _sessions.Where(session => !session.IsEnded && session.IsStillAt is null && session.Values.Any(value => value.IsPending)).ToList();
        if (sessions.Count == 0 || !_journal.IsLoaded)
        {
            return;
        }

        // Before the disk is asked again, not after: with a journal that cannot be written, nothing is done for a while.
        if (_hasJournalFailed && Now < _nextJournalTry)
        {
            return;
        }

        foreach (var session in sessions.Where(session => !Observe(session)).ToList())
        {
            sessions.Remove(session);
            End(session);
        }

        // Where a change was found just now, it is not clear yet who came last.
        sessions.RemoveAll(session => session.IsStillAt is not null);
        var isWriting = false;
        List<JournalKey> added = [];
        foreach (var (session, value) in Pending(sessions))
        {
            if (IsSame(value.Target, value.Known))
            {
                Finish(value);
                continue;
            }

            isWriting = true;
            if (!IsSame(value.Target, value.Original))
            {
                var key = session.KeyOf(value);
                var note = _journal.Find(key)?.Extend(value.Target);
                if (note is null)
                {
                    added.Add(key);
                    note = new(value.Original, value.Target, value.Target);
                }

                _journal.Set(session.Native, value.IsMute, note with { Before = value.Original }, session.Volume.Original);
                _unclaimed.Remove(key);
                Unsettle(session);
            }
        }

        if (!isWriting)
        {
            return;
        }

        _nextWrite = Now + WriteInterval;
        NoteProcesses();
        var hadToSave = _journal.IsDirty;
        var isSaved = TrySaveJournal();
        if (!isSaved)
        {
            // Nothing will be written that they would be about.
            added.ForEach(key => _journal.Replace(key, null));
        }
        else
        {
            added.ForEach(key => _written[key] = []);
        }

        foreach (var session in sessions)
        {
            // The disk took its time, in which somebody else may have been here. Then the note is not the right one.
            var touchedAt = session.TouchedAt;
            if (hadToSave && !Observe(session, isLater: true))
            {
                End(session);
                continue;
            }

            foreach (var (_, value) in Pending([session]))
            {
                // The way back needs no note. Everything else does.
                if (session.TouchedAt == touchedAt && (isSaved || IsSame(value.Target, value.Original)))
                {
                    if (WriteOne(session, value, value.Target))
                    {
                        Finish(value);
                    }
                    else
                    {
                        // It stays due.
                        session.IsStillAt = Now + RefusedTime;
                    }
                }
            }
        }
    }

    private static List<(Session Session, Value Value)> Pending(IEnumerable<Session> sessions) =>
        sessions.SelectMany(session => session.Values.Where(value => value.IsPending).Select(value => (session, value))).ToList();

    private void Finish(Value value)
    {
        // It is as the user wants it here, so it does not matter any more who changed it before.
        value.IsPending = false;
        IsChanged |= value.IsOutside;
        value.IsOutside = value.IsUnreported = false;
    }

    private bool WriteOne(Session session, Value value, float target)
    {
        if (!(value.IsMute ? session.Native.SetMuted(target != 0) : session.Native.SetVolume(target)))
        {
            return false;
        }

        value.Known = target;
        if (_written.TryGetValue(session.KeyOf(value), out var written))
        {
            written.Add(target);
        }

        session.WrittenAt = Now;
        IsChanged = true;
        Unsettle(session);
        return true;
    }

    private void End(Session session)
    {
        PutBack(session, isQuitting: false);
        session.IsEnded = true;
        session.ReleaseAt = Now + RememberTime;
        IsChanged = true;
        if (!_sessions.Exists(other => !other.IsEnded && other.Native.Key == session.Native.Key))
        {
            _programs.Remove(session.Native.Key);
        }
    }

    private void PutBack(Session session, bool isQuitting, bool isRetry = false)
    {
        var canRead = Observe(session);
        session.IsStillAt = null;
        if (!IsOurs(session))
        {
            return;
        }

        if (_journal.IsLoaded && !isQuitting && _sessions.Find(other => other != session && !other.IsEnded && other.Native.Id == session.Native.Id && Observe(other)) is { } twin)
        {
            // Another process of the program goes on. Windows remembers one value for both, and what was chosen there last is right.
            foreach (var (from, to) in twin.Values.Zip(session.Values))
            {
                to.Original = from.Original;
            }
        }

        // With a note also if nothing is SoundNation's any more, so that Windows stores this one last, after whatever is still on its way.
        foreach (var value in session.Values.Where(value => value.IsOwned || (isRetry ? value.IsRefused : _journal.Find(session.KeyOf(value)) is not null)))
        {
            var key = session.KeyOf(value);
            var isOwned = value.IsOwned;
            if (_journal.Find(key) is { } note)
            {
                // Whichever process ends last, Windows remembers its value, and gives it to the next one.
                _journal.Replace(key, note with { Before = value.Original });
            }

            value.IsRefused = canRead && !WriteOne(session, value, value.Original);
            if (canRead && !value.IsRefused)
            {
                session.ReleaseAt = Now + RememberTime;
                if (!_sessions.Exists(other => other.Native.Id == key.Id && other.IsEnded && other.Values.Any(left => left.IsMute == key.IsMute && left.IsOwned)))
                {
                    _unclaimed.Remove(key);
                }
            }
            else
            {
                // If only Windows refused, it is tried again.
                session.IsStillAt = canRead ? Now + RefusedTime : null;
                if (isOwned)
                {
                    // The note stays, and puts it back at the latest when the program or the device is there again.
                    _unclaimed.Add(key);
                }
            }
        }
    }

    // Any change of the volume or the mute, by anybody, has Windows wait again before it stores both.
    private void Unsettle(Session session)
    {
        foreach (var key in session.Values.Select(session.KeyOf).Where(key => _journal.Find(key) is not null))
        {
            _settling[key] = Now + RememberTime;
        }
    }

    // Reduces a note to what is still needed, once Windows has stored the last change.
    private void Settle(JournalKey key)
    {
        _settling.Remove(key);
        if (_unclaimed.Contains(key) || _journal.Find(key) is not { } note)
        {
            return;
        }

        var owned = _sessions
            .Where(session => session.Native.Id == key.Id)
            .OrderBy(session => session.WrittenAt)
            .Select(session => key.IsMute ? session.Mute : session.Volume)
            .Where(value => value.IsOwned)
            .ToList();
        _journal.Replace(key, owned.Count == 0 ? null : note with
        {
            Before = owned[^1].Original,
            Low = owned.Min(value => value.Known),
            High = owned.Max(value => value.Known),
        });
        if (_journal.Entries.FirstOrDefault(entry => entry.Id == key.Id) is { } entry)
        {
            NoteProcesses(entry, processes: null);
        }

        if (owned.Count == 0)
        {
            _written.Remove(key);
        }
        else
        {
            _written[key] = [.. owned.Select(value => value.Known)];
        }

        IsChanged = true;
    }

    private ImmutableArray<MixerChange> FindChanges()
    {
        var running = _sessions
            .Where(session => !session.IsEnded && session.Values.Any(value => value.IsOwned))
            .Select(session => new MixerChange(session.Native.Name, session.Native.DeviceName, session.Before, session.Now) { DeviceId = session.Native.DeviceId });
        var waiting = _journal.Entries
            .Where(entry => _unclaimed.Contains(new(entry.Id, IsMute: false)) || _unclaimed.Contains(new(entry.Id, IsMute: true)))
            .Select(entry => new MixerChange(
                entry.App ?? "", entry.Device ?? "", Session.ToLevel(entry.Volume?.Before ?? entry.ShownVolume, entry.Mute?.Before ?? 0), Now: null)
            {
                DeviceId = entry.DeviceId,
            });
        return [.. running.Concat(waiting).Distinct().OrderBy(change => change.AppName, StringComparer.CurrentCultureIgnoreCase)];
    }

    private TimeSpan? NextTime()
    {
        TimeSpan? next = null;
        foreach (var session in _sessions)
        {
            Take(session.IsStillAt);
            if (session.IsEnded)
            {
                Take(session.ReleaseAt);
            }
        }

        foreach (var due in _settling.Values)
        {
            Take(due);
        }

        if (!_journal.IsLoaded || _journal.IsDirty)
        {
            Take(_nextJournalTry);
        }
        else if (_sessions.Exists(session => !session.IsEnded && session.IsStillAt is null && session.Values.Any(value => value.IsPending)))
        {
            Take(_nextWrite);
        }

        return next is { } due2 ? TimeSpan.FromTicks(Math.Max(0, (due2 - Now).Ticks)) : null;

        void Take(TimeSpan? due)
        {
            if (due < next || next is null)
            {
                next = due ?? next;
            }
        }
    }

    private sealed class Session(IAppSession native)
    {
        public IAppSession Native => native;

        public Value Volume { get; } = new(isMute: false);

        public Value Mute { get; } = new(isMute: true);

        public Value[] Values => field ??= [Volume, Mute];

        /// <summary>Gets or sets a value indicating whether its program or device is gone. It is kept until Windows has stored what was put back.</summary>
        public bool IsEnded { get; set; }

        public TimeSpan? ReleaseAt { get; set; }

        public TimeSpan AppearedAt { get; init; }

        /// <summary>Gets or sets when to look what somebody else did, if they did something.</summary>
        public TimeSpan? IsStillAt { get; set; }

        /// <summary>Gets or sets which change was the last one of somebody else.</summary>
        public long TouchedAt { get; set; }

        /// <summary>Gets or sets when SoundNation wrote last.</summary>
        public TimeSpan WrittenAt { get; set; } = TimeSpan.MinValue / 2;

        /// <summary>Gets what Windows has now.</summary>
        public MixLevel Now => ToLevel(Volume.Known, Mute.Known);

        /// <summary>Gets what goes back.</summary>
        public MixLevel Before => ToLevel(Volume.Original, Mute.Original);

        public static MixLevel ToLevel(float volume, float mute) => new((int)Math.Round(volume * 100), mute != 0);

        public JournalKey KeyOf(Value value) => new(native.Id, value.IsMute);
    }

    // The volume or the mute of a session. A mute is 0 or 1.
    private sealed class Value(bool isMute)
    {
        public bool IsMute => isMute;

        public float Original { get; set; }

        /// <summary>Gets or sets what Windows has, as far as is known.</summary>
        public float Known { get; set; }

        /// <summary>Gets or sets the factor for the volume, or the wish to mute.</summary>
        public float Want { get; set; }

        /// <summary>Gets or sets which change <see cref="Want"/> came with.</summary>
        public long WantedAt { get; set; }

        /// <summary>Gets or sets a value indicating whether the user changed something here that it does not follow yet.</summary>
        public bool IsPending { get; set; }

        /// <summary>Gets or sets a value indicating whether something else changed it last.</summary>
        public bool IsOutside { get; set; }

        /// <summary>Gets or sets a value indicating whether that was perhaps found before Windows reported it.</summary>
        public bool IsUnreported { get; set; }

        /// <summary>Gets or sets a value indicating whether something else is known to have set it since it was last read.</summary>
        public bool IsReported { get; set; }

        /// <summary>Gets or sets a value indicating whether Windows refused to have it put back.</summary>
        public bool IsRefused { get; set; }

        /// <summary>Gets a value indicating whether the value in Windows is SoundNation's.</summary>
        public bool IsOwned => !IsSame(Known, Original);

        public float Target => isMute ? Math.Max(Original, Want) : Original * Want;

        public float In((float Volume, bool IsMuted) read) => isMute ? (read.IsMuted ? 1 : 0) : read.Volume;
    }
}

/// <summary>
/// What the mixer sees in Windows at one moment.
/// </summary>
/// <param name="Apps">The apps, by name.</param>
/// <param name="Changes">What is different because of SoundNation.</param>
/// <param name="Problem">Why it does not work, if it does not.</param>
public sealed record MixerSnapshot(ImmutableArray<MixerApp> Apps, ImmutableArray<MixerChange> Changes, MixerProblem Problem)
{
    /// <summary>Gets a value indicating whether the device of apps can be chosen.</summary>
    public bool CanChooseDevice { get; init; }

    /// <summary>Gets the programs whose device is different because of SoundNation.</summary>
    public ImmutableArray<MixerDeviceChange> DeviceChanges { get; init; } = [];

    /// <summary>Gets a value indicating whether these are on the disk.</summary>
    public bool AreDeviceNotesSaved { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether, with faders that change nothing, something will still be put back: there is a problem, or Windows refused
    /// something. Programs that do not run are not waited for.
    /// </summary>
    public bool IsWaiting => Problem != MixerProblem.None || Changes.Any(change => change.Now is not null);
}
