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
/// <para>On the UI thread only. Windows is asked in the background, one switch at a time; a newer wish takes the place of one that waits.</para>
/// <para>Windows keeps the choice. SoundNation reads it back, tells the user if Windows did not take it, and never tries a second time.</para>
/// </remarks>
internal sealed class OutputControl : IDisposable
{
    private readonly DeviceLists _devices;
    private readonly DeviceNames _names;
    private readonly AudioControl _audio;
    private readonly SettingsService _settings;
    private readonly Notices _notices;
    private readonly Func<IWindowsOutput?> _windows;
    private readonly DispatcherTimer _quiet = new();

    private Wish? _running;
    private Wish? _waiting;

    // Only while the user wants their order to be followed.
    private OutputFollower? _follower;
    private bool _hasLooked;

    // The user has switched since the devices began to change, and that counts more.
    private bool _isOverruled;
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

    /// <summary>Gets a value indicating whether a switch runs.</summary>
    internal bool IsSwitching => _running is not null;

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
        Ask(new(id, reason));
    }

    /// <summary>
    /// Switches to the next connected device of the order, and says which one that is. This is what the hotkey does.
    /// </summary>
    public async Task SwitchToNextAsync()
    {
        // The first press may come before any page has needed the devices.
        if (!_devices.IsLoaded)
        {
            await _devices.Load();
        }

        if (_disposed)
        {
            return;
        }

        var order = Order.Select(choice => choice.DeviceId!).ToList();
        var connected = _devices.Outputs.Select(device => device.Id).ToList();
        if (OutputSwitch.FindNext(order, connected, (_waiting ?? _running)?.Target ?? CurrentId) is { } next)
        {
            Ask(new(next, OutputReason.Elsewhere));
        }
        else
        {
            Answered?.Invoke(this, order.Count == 0 ? Texts.Outputs_NoOrder : Texts.Outputs_NoOther);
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
        if (_follower is null || !_devices.IsRead)
        {
            return;
        }

        var connected = _devices.Playback.Select(device => device.Id).ToList();
        var outputs = _devices.Outputs.Select(device => device.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // What others hear is connected, but it is not for the user.
        var order = Order.Select(choice => choice.DeviceId!)
            .Where(id => outputs.Contains(id) || !connected.Contains(id, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var step = _follower.Look(order, connected, new(CurrentId, _devices.Playback.FirstOrDefault(device => device.IsDefaultForCalls)?.Id));
        _hasLooked = true;
        if (step is not null && !_isOverruled)
        {
            Ask(new(step.Target, OutputReason.Order, step.Left));
        }

        _isOverruled = false;
    }

    private void ChangeOrder(Func<ImmutableArray<AudioDeviceChoice>, ImmutableArray<AudioDeviceChoice>> change) =>
        _settings.Save(settings => settings with { Outputs = settings.Outputs with { Order = change(settings.Outputs.Order) } });

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        CurrentId = _devices.Playback.FirstOrDefault(device => device.IsDefault)?.Id;
        if (_follower is not null && _hasLooked)
        {
            _quiet.Stop();
            _quiet.Interval = QuietTime;
            _quiet.Start();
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
        _isOverruled = false;
        _hasLooked = false;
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

    private void Ask(Wish wish)
    {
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
        }
    }

    private async Task SwitchAsync(Wish wish)
    {
        var target = _devices.Outputs.FirstOrDefault(device => OutputSwitch.IsSame(device.Id, wish.Target));
        var windows = _windows();
        var before = target is null || windows is null ? null : await Task.Run(windows.Read);
        if (_disposed)
        {
            return;
        }

        if (target is null || windows is null || before is null)
        {
            Refuse(wish);
            return;
        }

        // Before the setup is done, and while it tries devices, it has the say about where the user hears SoundNation.
        var hearing = _settings.Current.Setup.Completed && _audio.Trial is null ? _settings.Current.Audio.Me?.DeviceId : null;
        var plan = OutputSwitch.Plan(target.Id, before, hearing, wish.Left);
        var after = before;
        if (plan.ChangesMain || plan.ChangesCommunications)
        {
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
            Refuse(wish);
            return;
        }

        CurrentId = target.Id;
        _follower?.OnSwitched(after);
        _isOverruled |= _quiet.IsEnabled && wish.Reason != OutputReason.Order;
        var isMicrophoneLeftOut = plan.ChangesHearing && MoveHearing(target, hearing);
        Changed?.Invoke(this, EventArgs.Empty);
        Tell(wish, plan, _names.Of(target.Id, target.Name), isMicrophoneLeftOut);
    }

    // Returns whether the user no longer hears their own microphone.
    private bool MoveHearing(AudioDeviceInfo target, string? from)
    {
        // The user may have chosen another one meanwhile.
        if (_audio.Trial is not null || !OutputSwitch.IsSame(_settings.Current.Audio.Me?.DeviceId, from))
        {
            return false;
        }

        // Before the device changes: on speakers it would howl.
        var isHeard = _audio is { IsMicrophoneOn: true, Microphone.Me: > 0 };
        if (isHeard)
        {
            _audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 0);
        }

        _audio.SelectDevice(EndpointRole.Me, target);
        return isHeard;
    }

    private void Tell(Wish wish, OutputSwitch plan, string name, bool isMicrophoneLeftOut)
    {
        if (wish.Reason == OutputReason.Elsewhere)
        {
            Answered?.Invoke(this, name);
        }

        if (isMicrophoneLeftOut)
        {
            _notices.Show(Texts.Outputs_HearYourselfOff.With(name));
        }
        else if (wish.Reason == OutputReason.Order && (plan.ChangesMain || plan.ChangesHearing))
        {
            _notices.Show(Texts.Outputs_Followed.With(name));
        }
        else if (wish.Reason == OutputReason.Page)
        {
            _notices.Say(Texts.Outputs_Switched.With(name));
        }
    }

    private void Refuse(Wish wish)
    {
        var name = GetOrder().FirstOrDefault(entry => OutputSwitch.IsSame(entry.Id, wish.Target))?.Name ?? Texts.Device_Unnamed;
        _notices.Show(Texts.Outputs_NotSwitched.With(name));
        if (wish.Reason == OutputReason.Elsewhere)
        {
            Answered?.Invoke(this, Texts.Outputs_NotSwitchedShort);
        }

        // Whoever shows the choice goes back to what is so.
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // What to switch to, and what Windows played to before a device came or went.
    private sealed record Wish(string Target, OutputReason Reason, OutputDefaults? Left = null);
}
