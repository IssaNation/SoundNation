using Avalonia.Threading;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Mixer;
using SoundNation.Core.Paths;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Services;

/// <summary>
/// The mixer of the app: it keeps the user's faders in the settings, passes them on to the <see cref="MixerThread"/>, and shows what
/// that finds in Windows.
/// </summary>
/// <remarks>Everything here is called on the UI thread, which never waits for Windows. Only <see cref="Stop"/> may be called on another one.</remarks>
internal sealed class MixerControl : IMixer, IDisposable
{
    /// <summary>
    /// When to look once more after another window came to the front. A game mostly fills the screen only a moment later.
    /// </summary>
    internal static readonly TimeSpan SecondLook = TimeSpan.FromSeconds(3);

    private readonly SettingsService _settings;
    private readonly AudioControl _audio;
    private readonly IProgramWatcher _programs;
    private readonly MixerThread _thread;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _secondLook;
    private readonly UiRefresh _snapshotRefresh;
    private readonly UiRefresh _metersRefresh;
    private readonly List<Action<MixerMeters>> _watchers = [];
    private volatile MixerSnapshot _snapshot = new([], [], MixerProblem.None);
    private volatile MixerMeters? _meters;
    private MixerWish _wish;
    private HashSet<string> _unsorted = [];
    private bool _isWatching;
    private bool _isDisposed;

    /// <param name="settings">The settings, with the faders.</param>
    /// <param name="audio">Mutes SoundNation's own channels.</param>
    /// <param name="programs">Finds games.</param>
    /// <param name="paths">Where the files are that say what was changed in Windows.</param>
    /// <param name="openSessions">Makes what finds the apps.</param>
    /// <param name="log">Records an event.</param>
    public MixerControl(
        SettingsService settings, AudioControl audio, IProgramWatcher programs, IAppPaths paths, Func<ISessionSink, ISessionSource> openSessions, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(programs);
        ArgumentNullException.ThrowIfNull(paths);

        _settings = settings;
        _audio = audio;
        _programs = programs;
        _wish = new() { Settings = settings.Current.Mixer, OthersDeviceId = settings.Current.Audio.Others?.DeviceId };
        State = CreateState();
        _saveTimer = new() { Interval = AudioControl.SaveDelay };
        _saveTimer.Tick += (_, _) => Save();
        _secondLook = new() { Interval = SecondLook };
        _secondLook.Tick += (_, _) =>
        {
            _secondLook.Stop();
            LookForGame();
        };
        _snapshotRefresh = new(OnSnapshot);
        _metersRefresh = new(OnMeters);
        settings.Changed += OnSettingsChanged;

        _thread = new(paths.MixerJournalPath, paths.MixerDevicesPath, openSessions, _wish, log);
        _thread.Changed += snapshot =>
        {
            _snapshot = snapshot;
            _snapshotRefresh.Request();
        };
        _thread.Start();
    }

    /// <inheritdoc/>
    public event EventHandler? Changed;

    /// <inheritdoc/>
    public MixerState State { get; private set; }

    /// <inheritdoc/>
    public void SetChannel(MixerChannel channel, MixLevel mix) => Change(_wish.Settings.With(channel, Limit(mix)), _wish.Settings[channel].IsMuted == mix.IsMuted);

    /// <inheritdoc/>
    public void SetBalance(int balance)
    {
        balance = Math.Clamp(balance, -100, 100);
        Change(_wish.Settings with { Balance = balance == 0 ? null : balance }, isSlider: true);
    }

    /// <inheritdoc/>
    public void SetAllMuted(bool isMuted)
    {
        // The microphone first, and not again: unmuting it is up to the user. "Only for me" ends muted with any use of a mute.
        if (_audio.IsOnlyForMe || (isMuted && !_wish.IsAllMuted))
        {
            _audio.SetMuted(EngineChannel.Microphone, true);
        }

        _audio.AreSoundsSilenced = isMuted;
        SetWish(_wish with { IsAllMuted = isMuted });
    }

    /// <inheritdoc/>
    public void SetApp(string key, MixLevel mix) => ChangeApp(key, app => app.With(Limit(mix)), _wish.Settings.App(key).Mix.IsMuted == mix.IsMuted);

    /// <inheritdoc/>
    public void Move(string key, MixerChannel channel) => ChangeApp(key, app => app with { Channel = channel });

    /// <inheritdoc/>
    public void SetLeftAlone(string key, bool isLeftAlone) => ChangeApp(key, app => app with { LeftAlone = isLeftAlone ? true : null });

    /// <inheritdoc/>
    public void SetDevice(string key, string? deviceId)
    {
        // The settings do not have it: Windows does, and shows it here a moment later.
        if (State.Apps.Any(app => app.Key == key && !app.IsLeftAlone))
        {
            _thread.SetDevice(key, deviceId);
        }
    }

    /// <inheritdoc/>
    public async Task LookAtDeviceAsync(string? key)
    {
        await _thread.LookAtDeviceAsync(key);
        OnSnapshot();
    }

    /// <inheritdoc/>
    public async Task<bool> KeepDeviceAsync(string program)
    {
        var isDone = await _thread.KeepDeviceAsync(program);
        OnSnapshot();
        return isDone;
    }

    /// <inheritdoc/>
    public async Task<bool> RestoreAsync()
    {
        // At once, so that it does not undo a device that is chosen from now on.
        var devices = _thread.RestoreDevicesAsync();

        // The faders before the volumes, and on the disk: after a crash in between, the next start must not apply them again.
        _saveTimer.Stop();
        _saveTimer.Start();
        _audio.AreSoundsSilenced = false;
        _wish = _wish with { Settings = _wish.Settings.Neutral(), IsAllMuted = false };
        Show();

        // If they cannot be saved the status strip says so. The apps still get their volume back.
        await Task.WhenAny(SaveAsync());

        // With what was moved since.
        var areVolumesDone = await _thread.RestoreVolumesAsync(_wish);
        OnSnapshot();
        return await devices && areVolumesDone;
    }

    /// <inheritdoc/>
    public IDisposable WatchMeters(Action<MixerMeters> receive)
    {
        ArgumentNullException.ThrowIfNull(receive);

        _watchers.Add(receive);
        if (_watchers.Count == 1)
        {
            _thread.WatchMeters(meters =>
            {
                _meters = meters;
                _metersRefresh.Request();
            });
        }

        return new MeterWatch(this, receive);
    }

    /// <inheritdoc/>
    public void SaveSliders()
    {
        if (_saveTimer.IsEnabled)
        {
            Save();
        }
    }

    /// <summary>
    /// Saves the faders and shows nothing more. The apps keep their levels until <see cref="Stop"/>.
    /// </summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        SaveSliders();
        _isDisposed = true;
        _secondLook.Stop();
        _snapshotRefresh.Dispose();
        _metersRefresh.Dispose();
        _settings.Changed -= OnSettingsChanged;
        Watch(false);
    }

    /// <summary>
    /// Gives all apps their own volume back and ends. Waits for it.
    /// </summary>
    /// <param name="limit">How long to wait at most.</param>
    /// <returns>Whether it is done.</returns>
    public bool Stop(TimeSpan limit) => _thread.Stop(limit);

    private static MixLevel Limit(MixLevel mix) => mix with { Percent = Math.Clamp(mix.Percent, 0, 100) };

    private void ChangeApp(string key, Func<MixerAppSettings, MixerAppSettings> change, bool isSlider = false)
    {
        if (State.Apps.Any(app => app.Key == key))
        {
            Change(_wish.Settings.With(key, change), isSlider);
        }
    }

    private void Change(MixerSettings settings, bool isSlider)
    {
        if (settings == _wish.Settings)
        {
            return;
        }

        // As the other sliders: once it rests. While it waits, what is in the settings does not count; see OnSettingsChanged.
        _saveTimer.Stop();
        _saveTimer.Start();
        SetWish(_wish with { Settings = settings });
        if (!isSlider)
        {
            Save();
        }
    }

    private void SetWish(MixerWish wish)
    {
        if (wish != _wish)
        {
            _wish = wish;
            _thread.SetWish(wish);
            Show();
        }
    }

    private void Save() => _ = Task.WhenAny(SaveAsync());

    private Task SaveAsync()
    {
        _saveTimer.Stop();
        var mixer = _wish.Settings;
        return _settings.UpdateAsync(settings => settings with { Mixer = mixer });
    }

    // The faders change there too when a profile goes on.
    private void OnSettingsChanged(object? sender, EventArgs e) => SetWish(_wish with
    {
        Settings = _saveTimer.IsEnabled ? _wish.Settings : _settings.Current.Mixer,
        OthersDeviceId = _settings.Current.Audio.Others?.DeviceId,
    });

    private void OnSnapshot()
    {
        Show();

        // Whoever is in no channel by itself could be a game. That is only looked at while there is such an app.
        var unsorted = State.Apps
            .Where(app => app.IsActive && _wish.Settings.App(app.Key).Channel is null && !_wish.SeenGames.Contains(app.Key) && AppSorting.Sort(app.Key, app.ExecutablePath) is null)
            .Select(app => app.Key)
            .ToHashSet();
        var isNew = !unsorted.IsSubsetOf(_unsorted);
        _unsorted = unsorted;
        Watch(unsorted.Count > 0 && !_isDisposed);
        if (isNew)
        {
            OnForegroundChanged(this, EventArgs.Empty);
        }
    }

    private void Watch(bool isWatching)
    {
        if (isWatching == _isWatching)
        {
            return;
        }

        _isWatching = isWatching;
        if (isWatching)
        {
            _programs.ForegroundChanged += OnForegroundChanged;
        }
        else
        {
            _programs.ForegroundChanged -= OnForegroundChanged;
        }
    }

    private void OnForegroundChanged(object? sender, EventArgs e)
    {
        LookForGame();
        _secondLook.Stop();
        _secondLook.Start();
    }

    private void LookForGame()
    {
        if (!_isDisposed && _unsorted.Count > 0
            && _programs.FindInFront() is { FillsScreen: true } front
            && AppSorting.Identify(front.Process.Path, File.Exists).Key is var key
            && _unsorted.Remove(key))
        {
            SetWish(_wish with { SeenGames = _wish.SeenGames.Add(key) });
        }
    }

    private void Show()
    {
        State = CreateState();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // What the user wants is here before the mixer's thread knows it.
    private MixerState CreateState()
    {
        var snapshot = _snapshot;
        return new()
        {
            Channels = [.. Enum.GetValues<MixerChannel>().Select(channel => _wish.Settings[channel])],
            Balance = _wish.Settings.EffectiveBalance,
            IsAllMuted = _wish.IsAllMuted,
            Apps = [.. snapshot.Apps.Select(app => app with
            {
                Channel = _wish.ChannelOf(app.Key, app.ExecutablePath),
                Mix = _wish.Settings.App(app.Key).Mix,
                IsLeftAlone = _wish.Settings.App(app.Key).IsLeftAlone,
            })],
            Changes = snapshot.Changes,
            DeviceChanges = snapshot.DeviceChanges,
            CanChooseDevice = snapshot.CanChooseDevice,
            AreDeviceNotesSaved = snapshot.AreDeviceNotesSaved,
            Problem = snapshot.Problem,
        };
    }

    private void OnMeters()
    {
        if (_meters is { } meters)
        {
            _watchers.ToList().ForEach(receive => receive(meters));
        }
    }

    private sealed class MeterWatch(MixerControl mixer, Action<MixerMeters> receive) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            mixer._watchers.Remove(receive);
            if (mixer._watchers.Count == 0)
            {
                mixer._thread.WatchMeters(null);
            }
        }
    }
}
