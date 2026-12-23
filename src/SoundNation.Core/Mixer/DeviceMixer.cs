using System.Collections.Immutable;

namespace SoundNation.Core.Mixer;

/// <summary>
/// Chooses the playback device of other programs when the user asks for it, and knows what they had before.
/// </summary>
/// <remarks>
/// <para>Windows keeps the device of a program itself, also when SoundNation has ended. So nothing is held in place here: a device is only written
/// when the user chooses one or wants the old one back, and whatever somebody else chose since then stays.</para>
/// <para>Before Windows is told, the disk has a note with what the program had before SoundNation's first change. If Windows does not say all of
/// what a program has, nothing is written for that program and its note is not touched.</para>
/// <para>Like <see cref="SessionMixer"/>, from which it knows the programs, it has no thread and no timer.</para>
/// </remarks>
internal sealed class DeviceMixer : IDisposable
{
    /// <summary>How long after a choice an app that does not follow Windows is told from one that does.</summary>
    public static readonly TimeSpan MoveTime = TimeSpan.FromSeconds(2);

    private static readonly AppDeviceRole[] Roles = Enum.GetValues<AppDeviceRole>();

    private readonly DeviceJournal _journal;
    private readonly SessionMixer _mixer;
    private readonly TimeProvider _time;
    private readonly long _start;

    // What Windows had for each program when it was last looked at, by role.
    private readonly Dictionary<string, string?[]> _known = new(StringComparer.OrdinalIgnoreCase);

    // The last choice made here for each app.
    private readonly Dictionary<string, Choice> _choices = [];
    private TimeSpan _nextJournalTry;

    /// <param name="journal">The notes, not loaded yet.</param>
    /// <param name="mixer">What knows the sessions.</param>
    /// <param name="time">The clock.</param>
    public DeviceMixer(DeviceJournal journal, SessionMixer mixer, TimeProvider time)
    {
        _journal = journal;
        _mixer = mixer;
        _time = time;
        _start = time.GetTimestamp();
        LoadJournal();
    }

    /// <summary>Gets or sets what reaches Windows, or <see langword="null"/> if this one does not have it.</summary>
    public IAppDevices? Devices { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="Complete"/> has something new.</summary>
    public bool IsChanged { get; set; }

    private TimeSpan Now => _time.GetElapsedTime(_start);

    /// <summary>Tells whether two IDs mean the same device. Windows does not always write them alike.</summary>
    public static bool IsSame(string? left, string? right) => left is not null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>A session is there. What could not be put back before is done now.</summary>
    /// <param name="session">The session.</param>
    public void Appeared(IAppSession session)
    {
        if (session.ProgramFile is { } program)
        {
            Refresh(program);
        }
    }

    /// <summary>Devices came or went, or have another name.</summary>
    public void DevicesChanged()
    {
        IsChanged = true;
        foreach (var entry in _journal.Entries.Where(entry => entry.IsToPutBack).ToList())
        {
            Refresh(entry.Program);
        }
    }

    /// <summary>Looks what Windows has now. Nobody tells when that changes.</summary>
    /// <param name="key">The app's key, or <see langword="null"/> for all.</param>
    public void Look(string? key)
    {
        foreach (var program in Programs(session => key is null || session.Key == key))
        {
            Refresh(program);
        }

        foreach (var (_, choice) in _choices.Where(choice => key is null || choice.Key == key))
        {
            IsChanged |= choice.Problem != MixerDeviceProblem.None;
            choice.Problem = MixerDeviceProblem.None;
        }
    }

    /// <summary>
    /// Chooses the device of an app, for all of its programs that have sound now.
    /// </summary>
    /// <param name="key">The app's key.</param>
    /// <param name="deviceId">The device's ID, or <see langword="null"/> for Windows' default.</param>
    public void SetDevice(string key, string? deviceId)
    {
        var programs = Programs(session => session.Key == key && !_mixer.IsVoice(session));
        if (Devices is not null && programs.Count > 0 && !_mixer.Wish.Settings.App(key).IsLeftAlone)
        {
            IsChanged = true;
            var choice = _choices[key] = new(deviceId ?? "", programs) { CheckAt = Now + MoveTime };
            choice.Problem = Choose(programs, choice.Device);
        }
    }

    /// <summary>
    /// Gives all programs the device that they had before SoundNation's first change.
    /// </summary>
    /// <param name="isLater">Whether to do later what cannot be done now, because a program has no sound or its device is not connected.</param>
    /// <returns>Whether nothing of SoundNation is left.</returns>
    public bool Restore(bool isLater)
    {
        IsChanged = true;
        _choices.Clear();
        if (!_journal.IsLoaded && !LoadJournal())
        {
            return false;
        }

        foreach (var entry in _journal.Entries.ToList())
        {
            PutBack(entry.Program);
            if (isLater && _journal.Find(entry.Program) is { } left)
            {
                _journal.Put(entry.Program, left with { IsToPutBack = true });
            }
        }

        return SaveJournal() && _journal.Entries.Count == 0;
    }

    /// <summary>Lets a program keep the device it has, as if the user had chosen it in Windows.</summary>
    /// <param name="program">Its file.</param>
    /// <returns>Whether the note about it is gone from the disk. If not, everything stays as it was.</returns>
    public bool Forget(string program)
    {
        var entry = _journal.Find(program);
        _journal.Put(program, null);
        IsChanged = true;
        if (SaveJournal())
        {
            return true;
        }

        _journal.Put(program, entry);
        return false;
    }

    /// <summary>
    /// Does everything that is due.
    /// </summary>
    /// <returns>When to come back if nothing else happens, or <see langword="null"/> for never.</returns>
    public TimeSpan? Run()
    {
        if (Now >= _nextJournalTry)
        {
            if (!_journal.IsLoaded && LoadJournal())
            {
                Look(null);
            }

            SaveJournal();
        }

        foreach (var (key, choice) in _choices.Where(choice => choice.Value.CheckAt <= Now))
        {
            choice.CheckAt = null;
            if (choice.Problem == MixerDeviceProblem.None && FindProblem(choice.Device) == MixerDeviceProblem.None)
            {
                choice.StillOn = _mixer.Sessions
                    .FirstOrDefault(session => session.Key == key && session.IsActive && !_mixer.IsVoice(session)
                        && !(choice.Device.Length == 0 ? Devices!.IsDefault(session.DeviceId) : IsSame(session.DeviceId, choice.Device)))?.DeviceId;
                IsChanged |= choice.StillOn is not null;
            }
        }

        ForgetEnded();
        var due = _choices.Values.Min(choice => choice.CheckAt);
        due = !_journal.IsLoaded || _journal.IsDirty ? TimeSpan.FromTicks(Math.Min(_nextJournalTry.Ticks, (due ?? TimeSpan.MaxValue).Ticks)) : due;
        return due is { } time ? TimeSpan.FromTicks(Math.Max(0, (time - Now).Ticks)) : null;
    }

    /// <summary>Adds what is known about devices to what the mixer sees.</summary>
    /// <param name="snapshot">What it sees.</param>
    public MixerSnapshot Complete(MixerSnapshot snapshot) => snapshot with
    {
        CanChooseDevice = Devices is not null,
        DeviceChanges = FindChanges(),
        AreDeviceNotesSaved = _journal is { IsLoaded: true, IsDirty: false },
        Apps = Devices is null ? snapshot.Apps : [.. snapshot.Apps.Select(app =>
        {
            var device = FindDevice(app.Key);
            var choice = _choices.GetValueOrDefault(app.Key);

            // Once it was changed elsewhere, or plays nothing there any more, the choice made here does not matter.
            var isCurrent = choice is not null && device?.Kind is MixerDeviceKind.Default or MixerDeviceKind.Chosen && IsSame(device.Id ?? "", choice.Device);
            return app with
            {
                Device = device,
                DeviceProblem = choice?.Problem ?? MixerDeviceProblem.None,
                StillOn = isCurrent ? app.Sessions.FirstOrDefault(session => session.IsActive && IsSame(session.DeviceId, choice!.StillOn)) : null,
            };
        })],
    };

    /// <inheritdoc/>
    public void Dispose()
    {
        SaveJournal();
        _journal.Dispose();
    }

    private static bool Has(string?[] devices, string device) => devices.All(other => IsSame(other, device));

    // The files of the programs that can be reached: those with a session of a single process.
    private List<string> Programs(Func<IAppSession, bool> isMeant) =>
        [.. _mixer.Sessions.Where(session => session.ProcessId is not null && isMeant(session)).Select(session => session.ProgramFile).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    // Windows has one device for all processes of a program, and any one of them will do to ask about it.
    private List<uint> Processes(string program) =>
        [.. _mixer.Sessions.Where(session => string.Equals(session.ProgramFile, program, StringComparison.OrdinalIgnoreCase)).Select(session => session.ProcessId).OfType<uint>().Distinct()];

    private string?[] Read(string program)
    {
        var processes = Processes(program);
        return [.. Roles.Select(role => processes.Select(process => Devices?.ReadDevice(process, program, role)).FirstOrDefault(device => device is not null))];
    }

    private bool Write(string program, AppDeviceRole role, string device) => Processes(program).Exists(process => Devices!.SetDevice(process, program, role, device));

    // Reads what a program has, and drops the notes that are not true any more.
    private string?[] Observe(string program)
    {
        var read = Read(program);
        if (!read.Contains(null) && _journal.Find(program) is { } entry)
        {
            foreach (var role in Roles)
            {
                entry = entry.With(role, entry.Note(role)?.Seen(read[(int)role]!));
            }

            _journal.Put(program, entry);
        }

        IsChanged |= _journal.IsDirty || _known.GetValueOrDefault(program)?.SequenceEqual(read) != true;
        return _known[program] = read;
    }

    private void Refresh(string program)
    {
        if (_journal.Find(program) is { IsToPutBack: true })
        {
            PutBack(program);
        }
        else
        {
            Observe(program);
        }
    }

    // The way back needs no new note: the one there is explains both devices.
    private void PutBack(string program)
    {
        if (Observe(program).Contains(null))
        {
            return;
        }

        foreach (var role in Roles)
        {
            if (_journal.Find(program)?.Note(role) is { } note)
            {
                Write(program, role, note.Before);
            }
        }

        Observe(program);
    }

    // Whether an app may be sent to a device now. The list that the user chose from can be old.
    private MixerDeviceProblem FindProblem(string device) =>
        device.Length == 0 ? MixerDeviceProblem.None
        : IsSame(device, _mixer.Wish.OthersDeviceId) ? MixerDeviceProblem.ForOthers
        : Devices!.CanPlayOn(device) ? MixerDeviceProblem.None
        : MixerDeviceProblem.NotConnected;

    private MixerDeviceProblem Choose(List<string> programs, string device)
    {
        if (FindProblem(device) is not MixerDeviceProblem.None and var problem)
        {
            return problem;
        }

        if (!_journal.IsLoaded && !LoadJournal())
        {
            return MixerDeviceProblem.NoJournal;
        }

        var known = programs.ToDictionary(program => program, Observe);
        var entries = programs.ToDictionary(program => program, _journal.Find);
        foreach (var (program, read) in known.Where(program => !program.Value.Contains(null)))
        {
            var entry = entries[program] ?? new() { Program = program };
            entry = entry with { App = _mixer.Sessions.First(session => string.Equals(session.ProgramFile, program, StringComparison.OrdinalIgnoreCase)).Name, IsToPutBack = false };
            foreach (var role in Roles.Where(role => !IsSame(read[(int)role], device)))
            {
                var note = entry.Note(role);
                if (note is null || !IsSame(note.Before, device))
                {
                    entry = entry.With(role, new(note?.Before ?? read[(int)role]!, device) { Last = read[(int)role] });
                }
            }

            _journal.Put(program, entry);
        }

        if (!SaveJournal())
        {
            foreach (var (program, entry) in entries)
            {
                _journal.Put(program, entry);
            }

            return MixerDeviceProblem.NoJournal;
        }

        foreach (var (program, read) in known.Where(program => !program.Value.Contains(null) && !Has(program.Value, device)))
        {
            // The disk took its time, in which somebody else may have been here. Then nothing is written, and the note is not the right one.
            if (!read.Zip(Read(program)).All(pair => IsSame(pair.First, pair.Second)))
            {
                _journal.Put(program, entries[program]);
                continue;
            }

            var isTaken = false;
            foreach (var role in Roles.Where(role => !IsSame(read[(int)role], device)))
            {
                isTaken |= Write(program, role, device);
            }

            // Without this choice, what the user wanted before it still counts.
            if (!isTaken && entries[program] is { IsToPutBack: true } && _journal.Find(program) is { } entry)
            {
                _journal.Put(program, entry with { IsToPutBack = true });
            }
        }

        var isDone = programs.ConvertAll(program => Has(Observe(program), device)).TrueForAll(isTaken => isTaken);
        SaveJournal();
        return isDone ? MixerDeviceProblem.None : MixerDeviceProblem.Refused;
    }

    // What is known about programs that have no sound and no note any more.
    private void ForgetEnded()
    {
        foreach (var program in _known.Keys.Where(IsEnded).ToList())
        {
            _known.Remove(program);
        }

        foreach (var (key, _) in _choices.Where(choice => choice.Value.CheckAt is null && choice.Value.Programs.TrueForAll(IsEnded)).ToList())
        {
            _choices.Remove(key);
        }

        bool IsEnded(string program) => _journal.Find(program) is null && Processes(program).Count == 0;
    }

    private bool LoadJournal()
    {
        var isLoaded = _journal.TryLoad();
        _nextJournalTry = isLoaded ? Now : Now + SessionMixer.RetryTime;
        return isLoaded;
    }

    private bool SaveJournal()
    {
        if (!_journal.IsLoaded)
        {
            return false;
        }

        var hadToSave = _journal.IsDirty;
        var isSaved = _journal.TrySave();
        _nextJournalTry = isSaved ? Now : Now + SessionMixer.RetryTime;
        IsChanged |= hadToSave && isSaved;
        return isSaved;
    }

    private MixerDevice? FindDevice(string key)
    {
        var devices = Programs(session => session.Key == key && !_mixer.IsVoice(session)).ConvertAll(program => Describe(_known.GetValueOrDefault(program) ?? [null]));
        return devices.Count == 0 ? null : devices.Find(device => device.Kind == MixerDeviceKind.Unknown) ?? Combine(devices);
    }

    private MixerDevice Describe(string?[] read)
    {
        if (read.Contains(null))
        {
            return new(MixerDeviceKind.Unknown);
        }

        // Windows' own settings may choose only for the first two roles. For the user that is the app's device.
        var isWindows = read[(int)AppDeviceRole.Communications] == "";
        return Combine([.. (isWindows ? read[..(int)AppDeviceRole.Communications] : read).Select(device => ToDevice(device!))]);
    }

    private MixerDevice ToDevice(string device) => device.Length == 0 ? new(MixerDeviceKind.Default) : new(MixerDeviceKind.Chosen, device, Devices?.FindName(device));

    private static MixerDevice Combine(List<MixerDevice> devices) =>
        devices.All(device => device.Kind == devices[0].Kind && string.Equals(device.Id, devices[0].Id, StringComparison.OrdinalIgnoreCase)) ? devices[0] : new(MixerDeviceKind.Mixed);

    private ImmutableArray<MixerDeviceChange> FindChanges() =>
    [
        .. _journal.Entries
            .Select(entry => new MixerDeviceChange(
                entry.Program,
                entry.App ?? Path.GetFileNameWithoutExtension(entry.Program),
                Combine([.. entry.Notes.Select(note => ToDevice(note.Now))]),
                Combine([.. entry.Notes.Select(note => ToDevice(note.Before))]),
                Processes(entry.Program).Count > 0,
                entry.IsToPutBack))
            .OrderBy(change => change.AppName, StringComparer.CurrentCultureIgnoreCase).ThenBy(change => change.Program, StringComparer.OrdinalIgnoreCase),
    ];

    private sealed class Choice(string device, List<string> programs)
    {
        public string Device => device;

        /// <summary>Gets the files of the programs it was made for.</summary>
        public List<string> Programs => programs;

        public MixerDeviceProblem Problem { get; set; }

        /// <summary>Gets or sets when to look whether the app has moved.</summary>
        public TimeSpan? CheckAt { get; set; }

        /// <summary>Gets or sets the device on which it was still playing then.</summary>
        public string? StillOn { get; set; }
    }
}
