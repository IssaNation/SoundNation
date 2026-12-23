using System.Collections.Immutable;
using Avalonia.Threading;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Outputs;
using SoundNation.Core.Settings;

namespace SoundNation.App.Services;

/// <summary>
/// One device of the user's order.
/// </summary>
/// <param name="Id">The device's ID.</param>
/// <param name="Name">What to show: the user's own name, or Windows'.</param>
/// <param name="WindowsName">What Windows calls it.</param>
/// <param name="State">How it is.</param>
internal sealed record OutputEntry(string Id, string Name, string WindowsName, OutputState State);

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
}

/// <summary>
/// Switches where Windows and SoundNation play, between the devices of the user's order.
/// </summary>
/// <remarks>
/// <para>On the UI thread only. Windows is asked in the background, one switch at a time; a newer wish takes the place of one that waits. While
/// the user's own wish waits or runs, the order has none.</para>
/// <para>Windows keeps the choice. SoundNation reads it back, tells the user if Windows did not take it, and never tries a second time.</para>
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
    private readonly DispatcherTimer _quiet = new();
    private readonly OutputWatch _watch = new();

    private Wish? _running;
    private Wish? _waiting;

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
    public OutputControl(DeviceLists devices, DeviceNames names, AudioControl audio, SettingsService settings, Notices notices, Func<IWindowsOutput?> windows)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(windows);

        _devices = devices;
        _names = names;
        _audio = audio;
        _settings = settings;
        _notices = notices;
        _windows = windows;
        _quiet.Tick += (_, _) => Look();
        devices.Changed += OnDevicesChanged;
        settings.Changed += OnSettingsChanged;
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

    /// <summary>Gets or sets how long the devices have to be quiet before the order is followed. A headset comes and goes while it connects.</summary>
    internal TimeSpan QuietTime { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets a value indicating whether a change of the devices waits for them to be quiet.</summary>
    internal bool IsWaitingForQuiet => _quiet.IsEnabled;

    /// <summary>Gets how long the wait is.</summary>
    internal TimeSpan Pause => _quiet.Interval;

    /// <summary>Gets a value indicating whether a switch runs, or is found for the hotkey.</summary>
    internal bool IsSwitching => _running is not null || _presses > 0;

    // Whether the user wants a switch that is not done yet.
    private bool IsByHand => _presses > 0 || _running is { Reason: not OutputReason.Order } || _waiting is { Reason: not OutputReason.Order };

    private OutputDefaults Defaults => new(CurrentId, _devices.Playback.FirstOrDefault(device => device.IsDefaultForCalls)?.Id);

    private List<string> Connected => [.. _devices.Playback.Select(device => device.Id)];

    private IEnumerable<AudioDeviceChoice> Order => _settings.Current.Outputs.Order
        .Where(choice => !string.IsNullOrEmpty(choice.DeviceId))
        .DistinctBy(choice => choice.DeviceId, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Begins to follow the order, if the user wants that. Otherwise the devices are not looked at.
    /// </summary>
    public void Start() => FollowOrNot();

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
            return new(id, _names.Of(id, windowsName), windowsName, state);
        }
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
            var windows = _waiting is null && _running is null ? _windows() : null;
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
        _waiting = null;
        _quiet.Stop();
        _devices.Changed -= OnDevicesChanged;
        _settings.Changed -= OnSettingsChanged;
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
            if (_watch.See(Connected, Defaults) && !OutputSwitch.IsSame(before, CurrentId) && own < 0)
            {
                _unseen.Clear();
                _follower?.OnChosen(Defaults, Connected);
                if (!OutputSwitch.IsSame(_ordered?.Target, CurrentId))
                {
                    _ordered = null;
                }
            }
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
        Changed?.Invoke(this, EventArgs.Empty);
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
        current = (_waiting ?? _running)?.Target ?? current;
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

        _waiting = wish;
        if (_running is null)
        {
            _ = RunAsync();
        }
    }

    private async Task RunAsync()
    {
        while (_waiting is { } wish)
        {
            (_running, _waiting) = (wish, null);
            await SwitchAsync(wish);
            _running = null;
            if (wish.Reason != OutputReason.Order)
            {
                // The order may have been due meanwhile. After a refusal it has its say about everything that happened.
                AwaitQuiet();
            }
        }
    }

    private async Task SwitchAsync(Wish wish)
    {
        var windows = _windows();
        var before = FindOutput(wish.Target) is null || windows is null ? null : await Task.Run(windows.Read);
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
        var target = FindOutput(wish.Target);
        if (target is null || windows is null || before is null)
        {
            Refuse(wish);
            return;
        }

        // Before the setup is done, and while it tries devices, it has the say about where the user hears SoundNation.
        var hearing = _settings.Current.Setup.Completed && _audio.Trial is null ? _settings.Current.Audio.Me?.DeviceId : null;
        var plan = OutputSwitch.Plan(target.Id, before, hearing, wish.Left, _watch.AreCallsAway);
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
        }

        if (_disposed)
        {
            return;
        }

        if (after is null || !OutputSwitch.IsSame(after.Main, target.Id))
        {
            _unseen.Remove(target.Id);
            Refuse(wish, hasBegun: after is not null && (OutputSwitch.IsSame(after.Console, target.Id) || (plan.ChangesCommunications && OutputSwitch.IsSame(after.Communications, target.Id))));
            return;
        }

        CurrentId = target.Id;
        _follower?.OnSwitched(after, wish.Connected);

        // Before what the user hears moves, and also if it stays: they may have put the headset down.
        if (plan.ChangesMain)
        {
            _audio.EndOnlyForMeMuted();
        }

        // The same once more: others may hear it since Windows was told.
        plan = plan with { ChangesHearing = plan.ChangesHearing && FindOutput(target.Id) is not null };
        var isMicrophoneLeftOut = plan.ChangesHearing && MoveHearing(target, hearing);
        Changed?.Invoke(this, EventArgs.Empty);
        Tell(wish, plan, _names.Of(target.Id, target.Name), isMicrophoneLeftOut, plan.IsDone(after));
    }

    private AudioDeviceInfo? FindOutput(string id) => _devices.Outputs.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, id));

    // Returns whether the user no longer hears their own microphone.
    private bool MoveHearing(AudioDeviceInfo target, string? from)
    {
        // The user may have chosen another one meanwhile.
        if (_audio.Trial is not null || !OutputSwitch.IsSame(_settings.Current.Audio.Me?.DeviceId, from))
        {
            return false;
        }

        if (!_audio.IsMicrophoneOn)
        {
            _audio.SelectDevice(EndpointRole.Me, target);
            return false;
        }

        // Also if it is silent by now: the settings may not have that yet.
        var isHeard = _audio.Microphone.Me > 0;
        _audio.SelectHearingWithoutMicrophone(target);
        return isHeard;
    }

    private void Tell(Wish wish, OutputSwitch plan, string name, bool isMicrophoneLeftOut, bool isDone)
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
        else if (wish.Reason == OutputReason.Page)
        {
            _notices.Say(Texts.Outputs_Switched.With(name));
        }

        // That the user was muted a moment ago, maybe because a device went, must not be gone with the next message.
        void Show(string text) => _notices.Show(_notices.Text == Texts.OnlyForMe_Ended ? $"{Texts.OnlyForMe_Ended} {text}" : text);
    }

    // It has begun if Windows moved some of the sound, but not what counts as the output.
    private void Refuse(Wish wish, bool hasBegun = false)
    {
        var name = GetOrder().FirstOrDefault(entry => OutputSwitch.IsSame(entry.Id, wish.Target))?.Name ?? Texts.Device_Unnamed;
        _notices.Show((hasBegun ? Texts.Outputs_PartlySwitched : Texts.Outputs_NotSwitched).With(name));
        if (wish.Reason == OutputReason.Elsewhere)
        {
            Answered?.Invoke(this, hasBegun ? Texts.Outputs_PartlySwitchedShort : Texts.Outputs_NotSwitchedShort);
        }

        // Whoever shows the choice goes back to what is so.
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed record Wish(string Target, OutputReason Reason)
    {
        /// <summary>Gets what Windows played to before a device came or went, for a wish of the order.</summary>
        public OutputDefaults? Left { get; init; }

        /// <summary>Gets the devices that were connected when the user asked, for a wish by hand.</summary>
        public IReadOnlyCollection<string>? Connected { get; init; }
    }
}
