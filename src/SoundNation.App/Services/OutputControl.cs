using System.Collections.Immutable;
using Avalonia.Threading;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Outputs;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;

namespace SoundNation.App.Services;

/// <summary>
/// One device of the user's order.
/// </summary>
/// <param name="Id">The device's ID.</param>
/// <param name="Name">What to show: the user's own name, or Windows'.</param>
/// <param name="WindowsName">What Windows calls it.</param>
/// <param name="State">How it is.</param>
internal sealed record OutputEntry(string Id, string Name, string WindowsName, OutputState State)
{
    /// <summary>Gets the name of the device to go back to when the user stops using this one, or <see langword="null"/> if there is none.</summary>
    public string? Before { get; init; }
}

/// <summary>
/// One line of a list to choose the output from.
/// </summary>
/// <param name="Id">The device's ID.</param>
/// <param name="Name">What to show.</param>
/// <param name="CanUse">Whether it can be switched to now.</param>
internal sealed record OutputChoice(string Id, string Name, bool CanUse)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// How a device of the user's order is.
/// </summary>
internal enum OutputState
{
    /// <summary>The devices have not been read yet.</summary>
    Unknown,

    /// <summary>It can be switched to.</summary>
    Ready,

    /// <summary>Windows plays to it.</summary>
    InUse,

    /// <summary>It is not connected.</summary>
    Absent,

    /// <summary>Others hear what plays there, so nothing is ever switched to it.</summary>
    ForOthers,
}

/// <summary>
/// Who wants to switch.
/// </summary>
internal enum OutputReason
{
    /// <summary>The user, on a page of the main window.</summary>
    Page,

    /// <summary>The user, while the main window may be hidden.</summary>
    Elsewhere,

    /// <summary>The order the user made, because a device came or went.</summary>
    Order,

    /// <summary>A profile that went on or off, or was given another device. For the order it counts as the user.</summary>
    Profile,
}

/// <summary>
/// Switches where Windows and SoundNation play: between the devices of the user's order, and to the device of a profile and back.
/// </summary>
/// <remarks>
/// <para>On the UI thread only. Windows is asked in the background, one switch at a time; a newer wish takes the place of one that waits. While
/// the user's own wish waits or runs, the order has none.</para>
/// <para>Windows keeps the choice. SoundNation reads it back, tells the user if Windows did not take it, and never tries a second time.</para>
/// <para>What a profile switches is noted in the settings (<see cref="ProfileOutput"/>), and that is on the disk before Windows is asked. So
/// it can be taken back after a crash too. The note is gone as soon as the user chooses an output themselves.</para>
/// </remarks>
internal sealed class OutputControl : IDisposable
{
    // How often a list that could not be read is read again while the order is followed, with a longer wait each time.
    private const int MaxRereads = 5;

    private readonly DeviceLists _devices;
    private readonly DeviceNames _names;
    private readonly AudioControl _audio;
    private readonly SettingsService _settings;
    private readonly Notices _notices;
    private readonly Func<IWindowsOutput?> _windows;
    private readonly Action<string> _log;
    private readonly DispatcherTimer _quiet = new();
    private readonly OutputWatch _watch = new();

    private Wish? _running;

    // The oldest first: one of a profile at most, and one of somebody else. What a profile wants is only found when its turn comes.
    private readonly List<Wish> _waiting = [];

    // The profile that is on and its device, as of the last change of the settings.
    private (string? Id, string? Device) _profile;

    // What profiles have switched, as far as this run knows. The note in the settings can have more: what a switch that is being prepared will do.
    private ProfileOutput? _done;

    // A wish of the profile that was left, because Windows did not say what is connected or in use, or the way back could not be made safe.
    private Wish? _left;

    // Whether what the profile wants waits for the setup, which tries devices.
    private bool _isProfileHeldBack;

    // Whether somebody has chosen another output in Windows since the wish of the profile that runs now.
    private bool _isOvertaken;

    // Completes when somebody wants something else while what a profile will have switched is being saved.
    private TaskCompletionSource? _newerWish;

    // Presses of the hotkey that have not become a wish yet.
    private int _presses;

    // What SoundNation has switched to that no list of the devices has shown yet, the oldest first. The lists come later, and not one for each.
    private readonly List<string> _unseen = [];

    // Only while the user wants their order to be followed.
    private OutputFollower? _follower;
    private bool _hasLooked;
    private int _rereads;

    // The last wish of the order, unless something else counts more by now.
    private Wish? _ordered;
    private bool _disposed;

    /// <param name="devices">The PC's devices.</param>
    /// <param name="names">Their names.</param>
    /// <param name="audio">What the user hears SoundNation on.</param>
    /// <param name="settings">The settings, with the order.</param>
    /// <param name="notices">Where to tell the user.</param>
    /// <param name="windows">Gets what changes Windows' default device, if anything does.</param>
    /// <param name="log">Records an event.</param>
    public OutputControl(
        DeviceLists devices, DeviceNames names, AudioControl audio, SettingsService settings, Notices notices, Func<IWindowsOutput?> windows, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(log);

        _devices = devices;
        _names = names;
        _audio = audio;
        _settings = settings;
        _notices = notices;
        _windows = windows;
        _log = log;
        _profile = ReadProfile();
        _done = Note;
        _quiet.Tick += (_, _) => Look();
        devices.Changed += OnDevicesChanged;
        settings.Changed += OnSettingsChanged;
        audio.TrialEnded += OnTrialEnded;
    }

    /// <summary>
    /// Raised after the order, a name, the devices or the one in use changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised with what became of a switch that the user asked for while the main window may be hidden: the new
    /// device's name, or why there is none, in a few words.
    /// </summary>
    public event EventHandler<string>? Answered;

    /// <summary>Gets the ID of the device Windows plays to, or <see langword="null"/> while it is not known or there is none.</summary>
    public string? CurrentId { get; private set; }

    /// <summary>
    /// Gets the device Windows played to before SoundNation switched, or <see langword="null"/> if SoundNation has not switched to the present
    /// one, or the one before is not connected.
    /// </summary>
    public AudioDeviceInfo? Before => _settings.Current.Outputs.Taken?.GetBefore(CurrentId) is { DeviceId: { } id } ? FindOutput(id) : null;

    /// <summary>Gets the name of <see cref="Before"/>, or <see langword="null"/>.</summary>
    public string? BeforeName => Before is { } before ? _names.Of(before.Id, before.Name) : null;

    /// <summary>Gets or sets how long the devices have to be quiet before the order is followed. A headset comes and goes while it connects.</summary>
    internal TimeSpan QuietTime { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets a value indicating whether a change of the devices waits for them to be quiet.</summary>
    internal bool IsWaitingForQuiet => _quiet.IsEnabled;

    /// <summary>Gets how long the wait is.</summary>
    internal TimeSpan Pause => _quiet.Interval;

    /// <summary>Gets a value indicating whether a switch runs, or is found for the hotkey.</summary>
    internal bool IsSwitching => _running is not null || _presses > 0;

    // Whether the user wants a switch that is not done yet.
    private bool IsByHand => _presses > 0 || _running is { Reason: not OutputReason.Order } || _waiting.Exists(wish => wish.Reason != OutputReason.Order);

    // Before the setup is done, and while it tries devices, it has the say about where the user hears SoundNation.
    private bool IsSetupInCharge => _audio.Trial is not null || !_settings.Current.Setup.Completed;

    private string? Hearing => _settings.Current.Audio.Me?.DeviceId;

    // The one that may go along with a switch: not if the user has chosen one for SoundNation alone.
    private string? HearingThatMoves => _settings.Current.Audio.MeFollowsOutput == false ? null : Hearing;

    private ProfileOutput? Note => _settings.Current.Profiles.Output;

    private OutputDefaults Defaults => new(CurrentId, _devices.Playback.FirstOrDefault(device => device.IsDefaultForCalls)?.Id);

    private List<string> Connected => [.. _devices.Playback.Select(device => device.Id)];

    private IEnumerable<AudioDeviceChoice> Order => _settings.Current.Outputs.Order
        .Where(choice => !string.IsNullOrEmpty(choice.DeviceId))
        .DistinctBy(choice => choice.DeviceId, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Begins to follow the order, if the user wants that, and takes back what a profile left behind that is not on any more. Otherwise the
    /// devices are not looked at.
    /// </summary>
    public void Start()
    {
        FollowOrNot();
        if (_settings.Current.Audio.MeFollowsOutput == true)
        {
            // Another output may have been chosen in Windows since the last run.
            _ = _devices.Load();
        }

        // A profile that was on before does not switch again: the user may have chosen another output since. But only the devices tell how its
        // last switch ended, if the app did not live to see that.
        var isNew = _settings.AtStartup.Profiles.Active != _settings.Current.Profiles.Active;
        if (Note is not null || (isNew && _profile.Device is not null))
        {
            Ask(new(null, OutputReason.Profile) { IsOnlyLook = !isNew && OutputSwitch.IsSame(Note?.To, _profile.Device) });
        }
    }

    /// <summary>
    /// Gets the devices of the user's order, the favorite first.
    /// </summary>
    public IReadOnlyList<OutputEntry> GetOrder()
    {
        var outputs = _devices.Outputs.ToList();
        return [.. Order.Select(Describe)];

        OutputEntry Describe(AudioDeviceChoice choice)
        {
            var id = choice.DeviceId!;
            var device = _devices.Playback.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, id));
            var windowsName = device?.Name ?? choice.Name ?? Texts.Device_Unknown;
            var state = !_devices.IsLoaded ? OutputState.Unknown
                : device is null ? OutputState.Absent
                : !outputs.Contains(device) ? OutputState.ForOthers
                : OutputSwitch.IsSame(id, CurrentId) ? OutputState.InUse
                : OutputState.Ready;
            return new(id, _names.Of(id, windowsName), windowsName, state) { Before = state == OutputState.InUse ? BeforeName : null };
        }
    }

    /// <summary>
    /// Gets the lines of a list to choose the output from: the devices of the user's order, and the one in use if it is another one.
    /// </summary>
    /// <param name="hasAll">Whether every other connected device is in it too, in place of those that are not connected.</param>
    public IReadOnlyList<OutputChoice> GetChoices(bool hasAll)
    {
        var choices = GetOrder()
            .Where(entry => !hasAll || entry.State is OutputState.Ready or OutputState.InUse)
            .Select(entry => new OutputChoice(
                entry.Id,
                entry.State == OutputState.Absent ? Texts.Device_Absent.With(entry.Name) : entry.Name,
                CanUse: entry.State is OutputState.Ready or OutputState.InUse))
            .ToList();
        choices.AddRange((hasAll ? GetMore() : []).Append(_devices.Playback.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, CurrentId)))
            .OfType<AudioDeviceInfo>()
            .Where(device => !choices.Exists(choice => OutputSwitch.IsSame(choice.Id, device.Id)))
            .DistinctBy(device => device.Id, StringComparer.OrdinalIgnoreCase)
            .Select(device => new OutputChoice(device.Id, _names.Of(device.Id, device.Name), CanUse: true))
            .ToList());
        return choices;
    }

    /// <summary>
    /// Gets the connected devices that could be added to the order.
    /// </summary>
    public IEnumerable<AudioDeviceInfo> GetMore()
    {
        var known = Order.Select(choice => choice.DeviceId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _devices.Outputs.Where(device => !known.Contains(device.Id));
    }

    /// <summary>
    /// Puts a device at the end of the order.
    /// </summary>
    public void Add(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        ChangeOrder(order => order.Any(choice => OutputSwitch.IsSame(choice.DeviceId, device.Id)) ? order : order.Add(new() { DeviceId = device.Id, Name = device.Name }));
    }

    /// <summary>
    /// Takes a device out of the order. Nothing is switched.
    /// </summary>
    public void Remove(string id) => ChangeOrder(order => order.RemoveAll(choice => OutputSwitch.IsSame(choice.DeviceId, id)));

    /// <summary>
    /// Moves a device in the order. Nothing is switched.
    /// </summary>
    /// <param name="id">The device's ID.</param>
    /// <param name="step">-1 for up, 1 for down.</param>
    public void Move(string id, int step)
    {
        var order = Order.ToList();
        var from = order.FindIndex(choice => OutputSwitch.IsSame(choice.DeviceId, id));
        if (from >= 0 && from + step >= 0 && from + step < order.Count)
        {
            var moved = order[from];
            order.RemoveAt(from);
            order.Insert(from + step, moved);
            ChangeOrder(_ => [.. order]);
        }
    }

    /// <summary>
    /// Switches to a device soon.
    /// </summary>
    /// <param name="id">The device's ID.</param>
    /// <param name="reason">Who wants it.</param>
    public void SwitchTo(string id, OutputReason reason)
    {
        ArgumentNullException.ThrowIfNull(id);

        // The hotkey was pressed before.
        _presses = 0;
        Ask(new(id, reason));
    }

    /// <summary>
    /// Switches back to the device from before SoundNation switched. Nothing happens if there is none; see <see cref="Before"/>.
    /// </summary>
    /// <param name="reason">Who wants it.</param>
    public void GoBack(OutputReason reason)
    {
        if (Before is { } before)
        {
            SwitchTo(before.Id, reason);
        }
    }

    /// <summary>
    /// Lets the user hear SoundNation on the device Windows plays to, from now on.
    /// </summary>
    public void LetSoundsFollow()
    {
        _settings.Save(settings => settings with
        {
            Audio = settings.Audio with { MeFollowsOutput = true },
            Setup = settings.Setup with { Completed = true },
        });
        if (!_devices.IsRead)
        {
            _ = _devices.Load();
        }
    }

    /// <summary>
    /// Switches to the next connected device of the order, and says which one that is. This is what the hotkey does.
    /// </summary>
    public async Task SwitchToNextAsync()
    {
        if (!Order.Any())
        {
            Answered?.Invoke(this, Texts.Outputs_NoOrder);
            return;
        }

        // The first press does also those that come while it asks.
        if (_presses++ > 0)
        {
            return;
        }

        try
        {
            // The first press may come before any page has needed the devices, or Windows did not give them at the last look.
            if (!_devices.IsRead)
            {
                await _devices.Load();
            }

            // Somebody may have switched in Windows a moment ago.
            var windows = _waiting.Count == 0 && _running is null ? _windows() : null;
            var now = windows is null ? null : await Task.Run(windows.Read);
            if (!_disposed && _presses > 0)
            {
                if (windows is not null && now is null)
                {
                    // The next one after which?
                    Answered?.Invoke(this, Texts.Outputs_NotSwitchedShort);
                    AwaitQuiet();
                    return;
                }

                SwitchToNext(now is null ? CurrentId : now.Main);
            }
        }
        finally
        {
            _presses = 0;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _waiting.Clear();
        _newerWish?.TrySetResult();
        _quiet.Stop();
        _devices.Changed -= OnDevicesChanged;
        _settings.Changed -= OnSettingsChanged;
        _audio.TrialEnded -= OnTrialEnded;
    }

    /// <summary>
    /// Compares the devices with those of the last look, and switches if the order says so.
    /// </summary>
    internal void Look()
    {
        _quiet.Stop();

        // After the user's own wish, the quiet time begins again.
        if (_follower is null || IsByHand)
        {
            return;
        }

        if (!_devices.IsRead)
        {
            _rereads++;
            _ = _devices.Load();
            return;
        }

        var connected = Connected;
        var outputs = _devices.Outputs.Select(device => device.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // What others hear is connected, but it is not for the user.
        var order = Order.Select(choice => choice.DeviceId!)
            .Where(id => outputs.Contains(id) || !connected.Contains(id, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var step = _follower.Look(order, connected, Defaults);
        _hasLooked = true;
        if (step is not null)
        {
            _ordered = new(step.Target, OutputReason.Order) { Left = step.Left };
            Ask(_ordered);
        }
    }

    private void ChangeOrder(Func<ImmutableArray<AudioDeviceChoice>, ImmutableArray<AudioDeviceChoice>> change) =>
        _settings.Save(settings => settings with { Outputs = settings.Outputs with { Order = change(settings.Outputs.Order) } });

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        var before = CurrentId;
        CurrentId = _devices.Playback.FirstOrDefault(device => device.IsDefault)?.Id;
        if (_devices.IsRead)
        {
            _rereads = 0;

            // What SoundNation itself has just switched to is known already.
            var own = _unseen.FindIndex(id => OutputSwitch.IsSame(id, CurrentId));
            _unseen.RemoveRange(0, own + 1);
            var isChosen = _watch.See(Connected, Defaults) && !OutputSwitch.IsSame(before, CurrentId) && own < 0;

            // While the news of a switch of its own is on its way, what calls have had may come from that.
            LetGo(_watch.AreCallsChosen && own < 0 && _unseen.Count == 0 ? Defaults.Communications : null);
            if (isChosen)
            {
                _unseen.Clear();
                NoteTaken(null, null);
                _follower?.OnChosen(Defaults, Connected);
                if (!OutputSwitch.IsSame(_ordered?.Target, CurrentId))
                {
                    _ordered = null;
                }

                // What a profile wanted before that counts no more. If its switch runs, that ends it itself.
                _waiting.RemoveAll(wish => wish.Reason == OutputReason.Profile);
                _isOvertaken = true;
                if (_running is not { Reason: OutputReason.Profile })
                {
                    ForgetProfile();
                }
            }

            // Not while the user switches themselves: that counts more, unless it is refused.
            if (_left is { } left && !IsByHand)
            {
                _left = null;
                Ask(left);
            }

            FollowWithSounds();
        }

        if (_hasLooked || !_devices.IsRead)
        {
            AwaitQuiet();
        }
        else
        {
            Look();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        FollowOrNot();
        LetGo(calls: null);
        FollowWithSounds();
        AskAfterSetup();
        if (ReadProfile() is var profile && profile != _profile)
        {
            _profile = profile;
            if (profile.Device is not null || Note is not null)
            {
                Ask(new(null, OutputReason.Profile));
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnTrialEnded(object? sender, EventArgs e)
    {
        FollowWithSounds();
        AskAfterSetup();
    }

    // Moves what the user hears SoundNation on to the device Windows plays to, if they want them to be the same: somebody may have chosen
    // another one in Windows, or a headset has gone. A switch of SoundNation's own does that itself.
    private void FollowWithSounds()
    {
        if (_disposed || _running is not null || _settings.Current.Audio.MeFollowsOutput != true || IsSetupInCharge
            || CurrentId is not { } current || OutputSwitch.IsSame(Hearing, current) || FindOutput(current) is not { } target)
        {
            return;
        }

        _audio.EndOnlyForMeMuted();
        if (MoveHearing(target, Hearing))
        {
            Show(Texts.Outputs_HearYourselfOff.With(_names.Of(target.Id, target.Name)));
        }
    }

    private void AskAfterSetup()
    {
        if (_isProfileHeldBack && !IsSetupInCharge)
        {
            _isProfileHeldBack = false;
            Ask(new(null, OutputReason.Profile));
        }
    }

    private (string? Id, string? Device) ReadProfile()
    {
        var profiles = _settings.Current.Profiles;
        return profiles.Find(profiles.Active) is { } profile ? (profile.Id, string.IsNullOrEmpty(profile.PlayOn?.DeviceId) ? null : profile.PlayOn.DeviceId) : default;
    }

    private void FollowOrNot()
    {
        if (_settings.Current.Outputs.IsFollowed == _follower is not null)
        {
            return;
        }

        _quiet.Stop();
        _hasLooked = false;
        _rereads = 0;
        _ordered = null;
        _follower = _follower is null ? new() : null;
        if (_devices.IsLoaded)
        {
            Look();
        }
        else if (_follower is not null)
        {
            _ = _devices.Load();
        }
    }

    // Begins the time after which the order is followed, or in which Windows may be able to give the devices again.
    private void AwaitQuiet()
    {
        _quiet.Stop();
        if (!_disposed && _follower is not null && (_devices.IsRead || _rereads < MaxRereads))
        {
            _quiet.Interval = _devices.IsRead ? QuietTime : QuietTime * (2 << _rereads);
            _quiet.Start();
        }
    }

    // Goes on from the device that is on its way, or else from the one in use, by one for each press.
    private void SwitchToNext(string? current)
    {
        var order = Order.Select(choice => choice.DeviceId!).ToList();
        var connected = _devices.Outputs.Select(device => device.Id).ToList();
        current = _waiting.LastOrDefault(wish => wish.Target is not null)?.Target ?? _running?.Target ?? current;
        string? next = null;
        for (; _presses > 0; _presses--)
        {
            next = OutputSwitch.FindNext(order, connected, next ?? current);
        }

        if (next is not null)
        {
            Ask(new(next, OutputReason.Elsewhere));
            return;
        }

        Answered?.Invoke(this, _devices.IsRead ? Texts.Outputs_NoOther : Texts.Outputs_NotSwitchedShort);
        AwaitQuiet();
    }

    private void Ask(Wish wish)
    {
        if (wish.Reason != OutputReason.Order && _devices.IsRead)
        {
            wish = wish with { Connected = Connected };
        }

        _waiting.RemoveAll(other => (other.Reason == OutputReason.Profile) == (wish.Reason == OutputReason.Profile));
        _waiting.Add(wish);
        _newerWish?.TrySetResult();
        if (_running is null)
        {
            _ = RunAsync();
        }
    }

    private async Task RunAsync()
    {
        while (_waiting is [var wish, ..])
        {
            _running = wish;
            _isOvertaken = false;
            _waiting.RemoveAt(0);
            if (wish.Reason == OutputReason.Profile)
            {
                // It looks for itself, and later than anything that was left before.
                _left = null;
                await FollowProfileAsync(wish);
            }
            else
            {
                await SwitchAsync(wish, wish.Target!);
            }

            _running = null;
            FollowWithSounds();
            if (wish.Reason != OutputReason.Order)
            {
                // The order may have been due meanwhile. After a refusal it has its say about everything that happened.
                AwaitQuiet();
            }
        }
    }

    // Finds what the profile that is on needs now, or what to take back, and does it.
    private async Task FollowProfileAsync(Wish wish)
    {
        if (!_devices.IsRead)
        {
            await _devices.Load();
        }

        // Everything is looked at again after each save that had to end first: much can happen meanwhile.
        for (var isRewritten = false; ;)
        {
            var now = await ReadInStepAsync();
            if (IsProfileStopped(wish))
            {
                return;
            }

            if (now is null)
            {
                break;
            }

            // From here until Windows is asked nothing waits, so all that is found is still so then.
            if (wish.IsOnlyLook)
            {
                SaveDone(_done?.Keep(now, Hearing, id => Connected.Contains(id, StringComparer.OrdinalIgnoreCase)));
                return;
            }

            // From what was done, and not from what was only noted for this switch: the user may have put something there meanwhile.
            var step = ProfileOutputStep.Find(_done, _profile.Device, now, HearingThatMoves, _watch.AreCallsAway, id => FindOutput(id) is not null);
            if (step.Switch is not { } plan)
            {
                SaveDone(step.Note);
                if (_profile.Device is { } wanted && !OutputSwitch.IsSame(wanted, now.Main))
                {
                    _log("Output of a profile: left as it is, because the device of the profile cannot be used now.");
                }

                return;
            }

            SaveNote(step.Note);
            wish = _running = wish with { Target = plan.Target, Connected = Connected };
            if (plan.ChangesMain)
            {
                _audio.EndOnlyForMeMuted();
            }

            // As long as a save is on its way, the file can still get something older than what counts now. Asked only once: it can end at any time.
            var isSaving = _settings.IsSaving;
            if (!isSaving && IsOnDisk(step))
            {
                await ChangeAsync(wish, plan, now, step);
                return;
            }

            if (!isSaving)
            {
                if (_settings.IsSaveFailing || isRewritten)
                {
                    LeaveUnsaved(wish, step, now);
                    return;
                }

                // Somebody has put another file there, such as from a backup, and only the changes since are in it.
                var (note, audio) = (Note, _settings.Current.Audio);
                _settings.SaveAgain(stored => stored with { Audio = MicrophoneGuard.Silenced(stored.Audio, audio), Profiles = stored.Profiles with { Output = note } });
                isRewritten = true;
            }

            // Whoever wants something else need not wait for a slow disk.
            _newerWish = new();
            await Task.WhenAny(_settings.FlushAsync(), _newerWish.Task);
            _newerWish = null;
            if (IsProfileStopped(wish))
            {
                return;
            }
        }

        // That is no reason to forget what is to be taken back.
        _left = wish with { Target = null };
        _log("Output of a profile: left as it is, because Windows did not say what it has.");
    }

    // What Windows has, once the list of the devices has it too. Until then somebody may have chosen another output, or one may have gone, and
    // the news of it is on its way.
    private async Task<OutputDefaults?> ReadInStepAsync()
    {
        var windows = _windows();
        for (var isSecond = false; windows is not null && _devices.IsRead; isSecond = true)
        {
            var now = await Task.Run(windows.Read);
            if (_disposed || now is null || OutputSwitch.IsSame(now.Main, CurrentId))
            {
                return now;
            }

            if (isSecond)
            {
                break;
            }

            await _devices.Load();
        }

        return null;
    }

    // Whether a crash right after the switch would leave everything as it should be: the way back is known, and who is silent now is so at the
    // next start too. They would be on another device then, and may not know that they are heard.
    private bool IsOnDisk(ProfileOutputStep step) => _settings.OnDisk is { } disk
        && (step.IsBack || disk.Profiles.Output == Note)
        && (step.Switch is not { ChangesMain: true } || MicrophoneGuard.IsAsSilent(disk.Audio, _settings.Current.Audio));

    private void LeaveUnsaved(Wish wish, ProfileOutputStep step, OutputDefaults now)
    {
        if (!wish.IsAgain)
        {
            _log("Output of a profile: left as it is, because the settings could not be saved.");
            Show((step.IsBack ? Texts.ProfileNotice_OutputNotBack : Texts.ProfileNotice_OutputNotSaved).With(NameOf(wish.Target!)));
        }

        _left = step.IsBack ? wish with { Target = null, IsAgain = true } : null;
        SaveDone(_done?.Keep(now, Hearing));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // For everybody but a profile.
    private async Task SwitchAsync(Wish wish, string id)
    {
        var windows = _windows();
        var before = FindOutput(id) is null || windows is null ? null : await Task.Run(windows.Read);
        if (_disposed)
        {
            return;
        }

        if (wish.Reason == OutputReason.Order && !ReferenceEquals(wish, _ordered))
        {
            // The user has chosen another one in Windows, or does not want the order to be followed any more.
            return;
        }

        // Only now: it may have gone meanwhile, or become the device others hear.
        if (before is null || FindOutput(id) is null)
        {
            Refuse(wish, id, step: null, before);
            return;
        }

        await ChangeAsync(wish, OutputSwitch.Plan(id, before, IsSetupInCharge ? null : HearingThatMoves, wish.Left, _watch.AreCallsAway), before);
    }

    // Asks Windows for what was found a moment ago, and does the rest once it is done. The step is for a profile.
    private async Task ChangeAsync(Wish wish, OutputSwitch plan, OutputDefaults before, ProfileOutputStep? step = null)
    {
        var (windows, target, hearing) = (_windows()!, FindOutput(plan.Target)!, Hearing);
        var after = before;
        if (plan.ChangesMain || plan.ChangesCommunications)
        {
            if (plan.ChangesMain)
            {
                _unseen.Add(target.Id);
            }

            after = await Task.Run(() =>
            {
                windows.Change(target.Id, plan.ChangesMain, plan.ChangesCommunications);
                return windows.Read();
            });
            if (after is null && step is not null && !_disposed)
            {
                // It may have switched all the same. The list of the devices sees that now, not when it could be a choice of the user. But it does
                // not have all of it, so Windows is asked once more.
                await _devices.Load();
                after = await Task.Run(windows.Read);
            }
        }

        if (_disposed)
        {
            return;
        }

        if (after is null || !OutputSwitch.IsSame(after.Main, target.Id))
        {
            _unseen.Remove(target.Id);
            if (step is not null && _isOvertaken)
            {
                // The user has moved on, and what is on now stays.
                ForgetProfile();
                _log("Output of a profile: another one was chosen while Windows switched.");
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            var hasBegun = after is not null
                && (OutputSwitch.IsSame(after.Console, target.Id) || (plan.ChangesCommunications && OutputSwitch.IsSame(after.Communications, target.Id)));
            Refuse(wish, target.Id, step, after, hasBegun);
            return;
        }

        CurrentId = target.Id;
        _follower?.OnSwitched(after, wish.Connected);

        // Before what the user hears moves, and also if it stays: they may have put the headset down.
        if (plan.ChangesMain)
        {
            _audio.EndOnlyForMeMuted();
        }

        // The same once more: since Windows was told, others may hear it, or the user has chosen a device for SoundNation alone.
        plan = plan with { ChangesHearing = plan.ChangesHearing && HearingThatMoves is not null && FindOutput(target.Id) is not null };
        var isMicrophoneLeftOut = plan.ChangesHearing && MoveHearing(target, hearing);
        if (plan.ChangesMain && step is null)
        {
            NoteTaken(before.Main, target.Id);
        }

        if (wish.Reason is OutputReason.Page or OutputReason.Elsewhere)
        {
            ForgetProfile();
        }

        if (step is not null)
        {
            KeepNote(after);
            _log($"Output of a profile: {(step.IsBack ? "back to the device before it" : "switched to its device")}{(plan.IsDone(after) ? "" : ", but not all sound")}.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
        Tell(wish, plan, _names.Of(target.Id, target.Name), isMicrophoneLeftOut, plan.IsDone(after), step?.IsBack == true);
    }

    // Whether the wish of a profile counts no more, after something that took a while.
    private bool IsProfileStopped(Wish wish)
    {
        if (_disposed)
        {
            return true;
        }

        if (_isOvertaken)
        {
            ForgetProfile();
            _log("Output of a profile: left as it is, because another one was chosen meanwhile.");
            return true;
        }

        if (_waiting.Count > 0)
        {
            // Whoever comes next finds the note, and Windows as it was.
            return true;
        }

        _isProfileHeldBack = IsSetupInCharge && !wish.IsOnlyLook;
        return _isProfileHeldBack;
    }

    // What the user takes away from a device of a profile is theirs. They have calls on the given device, if they have chosen it just now.
    private void LetGo(string? calls)
    {
        var done = _done?.LetGo(calls, Hearing);
        if (done == _done)
        {
            return;
        }

        if (_running is { Reason: OutputReason.Profile })
        {
            // That one saves what it finds itself, and all that it will have done.
            _done = done;
            return;
        }

        SaveDone(done);
    }

    // After a switch, all that was noted for it may be so. What is still away from where it was is to be taken back later, and nothing else. If
    // Windows does not say what it has, that is all of it.
    private void KeepNote(OutputDefaults? now) => SaveDone(now is null ? Note : Note?.Keep(now, Hearing));

    private void ForgetProfile()
    {
        _left = null;
        _isProfileHeldBack = false;
        SaveDone(null);
    }

    private void SaveDone(ProfileOutput? note)
    {
        _done = note;
        SaveNote(note);
    }

    private void SaveNote(ProfileOutput? note)
    {
        if (note != Note)
        {
            _settings.Save(settings => settings with { Profiles = settings.Profiles with { Output = note } });
        }
    }

    // A profile has a note of its own, and takes back what it did itself. Without a device, somebody has chosen one in Windows, and there
    // is nothing to go back to.
    private void NoteTaken(string? from, string? to)
    {
        var outputs = _settings.Current.Outputs;
        var before = string.IsNullOrEmpty(from) ? null
            : new AudioDeviceChoice { DeviceId = from, Name = _devices.Playback.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, from))?.Name };
        if ((to is null ? null : OutputTaken.After(outputs.Taken, before, to)) is var taken && taken != outputs.Taken)
        {
            _settings.Save(settings => settings with { Outputs = settings.Outputs with { Taken = taken } });
        }
    }

    private AudioDeviceInfo? FindOutput(string id) => _devices.Outputs.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, id));

    // Returns whether the user no longer hears their own microphone.
    private bool MoveHearing(AudioDeviceInfo target, string? from)
    {
        // The user may have chosen another one meanwhile.
        if (_audio.Trial is not null || !OutputSwitch.IsSame(Hearing, from))
        {
            return false;
        }

        // Also if it is off, or silent by now: it can be turned on again on the speakers, and the settings may not have the slider yet.
        var isHeard = _audio.IsMicrophoneOn && _audio.Microphone.Me > 0;
        _audio.SelectHearingWithoutMicrophone(target);
        return isHeard;
    }

    private void Tell(Wish wish, OutputSwitch plan, string name, bool isMicrophoneLeftOut, bool isDone, bool isBack)
    {
        if (wish.Reason == OutputReason.Elsewhere)
        {
            Answered?.Invoke(this, name);
        }

        if (isMicrophoneLeftOut)
        {
            // Two whole messages, because one takes the place of the other.
            var text = Texts.Outputs_HearYourselfOff.With(name);
            Show(isDone ? text : $"{text} {Texts.Outputs_PartlySwitched.With(name)}");
        }
        else if (!isDone)
        {
            Show(Texts.Outputs_PartlySwitched.With(name));
        }
        else if (wish.Reason == OutputReason.Order && (plan.ChangesMain || plan.ChangesHearing))
        {
            Show(Texts.Outputs_Followed.With(name));
        }
        else if (wish.Reason == OutputReason.Profile && (plan.ChangesMain || plan.ChangesHearing))
        {
            Show((isBack ? Texts.ProfileNotice_OutputBack : Texts.ProfileNotice_Output).With(name));
        }
        else if (wish.Reason == OutputReason.Page)
        {
            _notices.Say(Texts.Outputs_Switched.With(name));
        }
    }

    // That the user was muted a moment ago, maybe because a device went, must not be gone with the next message.
    private void Show(string text) =>
        _notices.Show(_notices.Text?.StartsWith(Texts.OnlyForMe_Ended, StringComparison.Ordinal) == true ? $"{Texts.OnlyForMe_Ended} {text}" : text);

    // It has begun if Windows moved some of the sound, but not what counts as the output.
    private void Refuse(Wish wish, string id, ProfileOutputStep? step, OutputDefaults? now, bool hasBegun = false)
    {
        if (step is not null)
        {
            KeepNote(now);
            _log($"Output of a profile: Windows did not switch {(step.IsBack ? "back" : "to its device")}.");
        }

        _notices.Show((hasBegun ? Texts.Outputs_PartlySwitched : Texts.Outputs_NotSwitched).With(NameOf(id)));
        if (wish.Reason == OutputReason.Elsewhere)
        {
            Answered?.Invoke(this, hasBegun ? Texts.Outputs_PartlySwitchedShort : Texts.Outputs_NotSwitchedShort);
        }

        // Whoever shows the choice goes back to what is so.
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private string NameOf(string id) =>
        GetOrder().FirstOrDefault(entry => OutputSwitch.IsSame(entry.Id, id))?.Name
        ?? _names.Of(id, _devices.Playback.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, id))?.Name)
        ?? Texts.Device_Unnamed;

    // One of a profile has no target: that is found when its turn comes.
    private sealed record Wish(string? Target, OutputReason Reason)
    {
        /// <summary>Gets what Windows played to before a device came or went, for a wish of the order.</summary>
        public OutputDefaults? Left { get; init; }

        /// <summary>Gets the devices that were connected when the user asked, for a wish by hand.</summary>
        public IReadOnlyCollection<string>? Connected { get; init; }

        /// <summary>Gets a value indicating whether a wish of a profile only looks what is still to be taken back, and switches nothing.</summary>
        public bool IsOnlyLook { get; init; }

        /// <summary>Gets a value indicating whether the user knows already that it could not be done.</summary>
        public bool IsAgain { get; init; }
    }
}
