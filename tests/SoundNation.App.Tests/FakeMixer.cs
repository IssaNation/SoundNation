using System.Collections.Immutable;
using Avalonia.Threading;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Tests;

/// <summary>
/// A mixer without Windows. It does at once what it is told, and a test can change everything from outside.
/// </summary>
internal sealed class FakeMixer : IMixer
{
    private readonly List<Action<MixerMeters>> _watchers = [];
    private MixerState _state = MixerState.Empty with { CanChooseDevice = true };

    public event EventHandler? Changed;

    public MixerState State
    {
        get => _state;
        set
        {
            _state = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets how many show the meters now.</summary>
    public int Watchers => _watchers.Count;

    /// <summary>Gets a value indicating whether something follows the state now.</summary>
    public bool IsFollowed => Changed is not null;

    /// <summary>Gets or sets what <see cref="RestoreAsync"/> returns.</summary>
    public bool CanRestore { get; set; } = true;

    /// <summary>Gets or sets what goes wrong with a device that is chosen, so that the app keeps the old one.</summary>
    public MixerDeviceProblem DeviceProblem { get; set; }

    /// <summary>Gets or sets a value indicating whether it can be noted that a program keeps its device.</summary>
    public bool CanKeep { get; set; } = true;

    /// <summary>Gets or sets what that waits for.</summary>
    public TaskCompletionSource? HoldKeep { get; set; }

    /// <summary>Gets the apps whose device was looked at.</summary>
    public List<string?> Looks { get; } = [];

    /// <summary>Makes an app with one session.</summary>
    public static MixerApp App(string key, string name, MixerChannel channel, int percent = 100, bool isMuted = false, bool isActive = true, bool isOutside = false) =>
        new(key, name, ExecutablePath: null, channel, new(percent, isMuted), IsLeftAlone: false, [new("Headphones", new(percent, isMuted), isOutside, isActive)])
        {
            Device = key == MixerApp.SystemSoundsKey ? null : new(MixerDeviceKind.Default),
        };

    public void SetChannel(MixerChannel channel, MixLevel mix) => State = State with { Channels = State.Channels.SetItem((int)channel, Limit(mix)) };

    public void SetBalance(int balance) => State = State with { Balance = Math.Clamp(balance, -100, 100) };

    public void SaveSliders()
    {
    }

    public void SetAllMuted(bool isMuted) => State = State with { IsAllMuted = isMuted };

    public void SetApp(string key, MixLevel mix) => Edit(key, app => app with { Mix = Limit(mix) });

    public void Move(string key, MixerChannel channel) => Edit(key, app => app with { Channel = channel });

    public void SetLeftAlone(string key, bool isLeftAlone) => Edit(key, app => app with { IsLeftAlone = isLeftAlone });

    // Not at once: only Windows knows the device, which answers a moment later.
    public void SetDevice(string key, string? deviceId) => Dispatcher.UIThread.Post(() => Edit(key, app => app with
    {
        Device = DeviceProblem != MixerDeviceProblem.None ? app.Device : new(deviceId is null ? MixerDeviceKind.Default : MixerDeviceKind.Chosen, deviceId, deviceId),
        DeviceProblem = DeviceProblem,
        StillOn = null,
    }));

    // After what was asked for before. It ends what is told about the last choice.
    public async Task LookAtDeviceAsync(string? key)
    {
        Looks.Add(key);
        await Dispatcher.UIThread.InvokeAsync(
            () => State = State with { Apps = [.. State.Apps.Select(app => key is null || app.Key == key ? app with { DeviceProblem = MixerDeviceProblem.None } : app)] },
            DispatcherPriority.Default);
    }

    public async Task<bool> KeepDeviceAsync(string program)
    {
        await (HoldKeep?.Task ?? Task.CompletedTask);
        State = State with { DeviceChanges = State.DeviceChanges.RemoveAll(change => CanKeep && change.Program == program) };
        return CanKeep;
    }

    public Task<bool> RestoreAsync()
    {
        State = MixerState.Empty with
        {
            CanChooseDevice = State.CanChooseDevice,
            AreDeviceNotesSaved = State.AreDeviceNotesSaved,
            Apps = [.. State.Apps.Select(app => app with { Mix = MixLevel.Neutral })],
            Changes = CanRestore ? [] : State.Changes,
            DeviceChanges = CanRestore ? [] : [.. State.DeviceChanges.Select(change => change with { IsToPutBack = true })],
        };
        return Task.FromResult(CanRestore);
    }

    public IDisposable WatchMeters(Action<MixerMeters> receive)
    {
        _watchers.Add(receive);
        return new Watch(this, receive);
    }

    /// <summary>Hands out meters: one value for each app, and the loudest for its channel.</summary>
    public void ShowMeters(params (string Key, float Peak)[] peaks)
    {
        var apps = peaks.ToImmutableDictionary(peak => peak.Key, peak => peak.Peak);
        var channels = Enum.GetValues<MixerChannel>()
            .Select(channel => State.Apps.Where(app => app.Channel == channel).Select(app => apps.GetValueOrDefault(app.Key)).DefaultIfEmpty().Max());
        var meters = new MixerMeters([.. channels], apps);
        _watchers.ToList().ForEach(watcher => watcher(meters));
    }

    private static MixLevel Limit(MixLevel mix) => mix with { Percent = Math.Clamp(mix.Percent, 0, 100) };

    private void Edit(string key, Func<MixerApp, MixerApp> edit) =>
        State = State with { Apps = [.. State.Apps.Select(app => app.Key == key ? edit(app) : app)] };

    private sealed class Watch(FakeMixer mixer, Action<MixerMeters> receive) : IDisposable
    {
        public void Dispose() => mixer._watchers.Remove(receive);
    }
}
