using System.Collections.Immutable;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Tests;

/// <summary>
/// A mixer without Windows. It does at once what it is told, and a test can change everything from outside.
/// </summary>
internal sealed class FakeMixer : IMixer
{
    private readonly List<Action<MixerMeters>> _watchers = [];
    private MixerState _state = MixerState.Empty;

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

    /// <summary>Makes an app with one session.</summary>
    public static MixerApp App(string key, string name, MixerChannel channel, int percent = 100, bool isMuted = false, bool isActive = true, bool isOutside = false) =>
        new(key, name, ExecutablePath: null, channel, new(percent, isMuted), IsLeftAlone: false, [new("Headphones", new(percent, isMuted), isOutside, isActive)]);

    public void SetChannel(MixerChannel channel, MixLevel mix) => State = State with { Channels = State.Channels.SetItem((int)channel, Limit(mix)) };

    public void SetBalance(int balance) => State = State with { Balance = Math.Clamp(balance, -100, 100) };

    public void SetAllMuted(bool isMuted) => State = State with { IsAllMuted = isMuted };

    public void SetApp(string key, MixLevel mix) => Edit(key, app => app with { Mix = Limit(mix) });

    public void Move(string key, MixerChannel channel) => Edit(key, app => app with { Channel = channel });

    public void SetLeftAlone(string key, bool isLeftAlone) => Edit(key, app => app with { IsLeftAlone = isLeftAlone });

    public Task<bool> RestoreAsync()
    {
        State = MixerState.Empty with
        {
            Apps = [.. State.Apps.Select(app => app with { Mix = MixLevel.Neutral })],
            Changes = CanRestore ? [] : State.Changes,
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
