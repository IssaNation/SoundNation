using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Fetches the engine of the voice changer in the background and hands it to the voice changer.
/// </summary>
/// <remarks>On the UI thread only. All that takes time runs in the background.</remarks>
internal sealed class EngineFetching : IEngineFetching, IDisposable
{
    // Over how long the speed is measured. A shorter time makes the time that is left jump.
    private static readonly TimeSpan SpeedTime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ShortestSpeedTime = TimeSpan.FromSeconds(3);

    private readonly SettingsService _settings;
    private readonly AudioControl _audio;
    private readonly IVoiceChanging _changer;
    private readonly string _usualHome;
    private readonly EngineList _list;
    private readonly FileFetcher _fetcher;
    private readonly Func<string, CancellationToken, Task> _compile;
    private readonly Func<NvidiaCheck> _findCard;
    private readonly Action<string> _log;
    private readonly TimeProvider _time;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    // When how much was there, for the speed.
    private readonly Queue<(long Time, long Bytes)> _samples = [];

    // Written by the installer on its thread.
    private readonly Lock _gate = new();
    private InstallProgress _latest;

    private CancellationTokenSource? _stop;

    // What runs in the background, and the same with what follows on the UI thread.
    private Task _work = Task.CompletedTask;
    private Task _run = Task.CompletedTask;
    private bool _isDeleting;
    private bool _isDisposed;

    /// <param name="settings">The settings, which know the place of the engine.</param>
    /// <param name="audio">Changes the settings of the voice changer.</param>
    /// <param name="changer">Gets the engine once it is complete.</param>
    /// <param name="usualHome">Where the engine goes unless the user chooses another place.</param>
    /// <param name="list">The parts of the engine.</param>
    /// <param name="fetcher">Downloads them.</param>
    /// <param name="compile">Lets an engine compile its scripts; see <see cref="EngineInstaller"/>.</param>
    /// <param name="findCard">Looks for a graphics card. It runs in the background.</param>
    /// <param name="log">Records an event. It never gets a name or a path of the user's.</param>
    /// <param name="time">The clock.</param>
    public EngineFetching(
        SettingsService settings,
        AudioControl audio,
        IVoiceChanging changer,
        string usualHome,
        EngineList list,
        FileFetcher fetcher,
        Func<string, CancellationToken, Task> compile,
        Func<NvidiaCheck> findCard,
        Action<string> log,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(changer);
        ArgumentException.ThrowIfNullOrWhiteSpace(usualHome);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(fetcher);
        ArgumentNullException.ThrowIfNull(compile);
        ArgumentNullException.ThrowIfNull(findCard);
        ArgumentNullException.ThrowIfNull(log);

        _settings = settings;
        _audio = audio;
        _changer = changer;
        _usualHome = usualHome;
        _list = list;
        _fetcher = fetcher;
        _compile = compile;
        _findCard = findCard;
        _log = log;
        _time = time ?? TimeProvider.System;
        _timer.Tick += (_, _) => Update();
    }

    public event EventHandler? Changed;

    public FetchState State { get; private set; }

    public FetchProblem Problem { get; private set; }

    public InstallProgress Progress { get; private set; }

    public TimeSpan? TimeLeft { get; private set; }

    public bool IsOwn => _changer.EngineFolder is { } engine && IsSame(engine, Installer.Engine);

    private EngineInstaller Installer => CreateInstaller(_settings.Current.Audio.Changer.EngineHome is { Length: > 0 } home && Path.IsPathFullyQualified(home) ? home : _usualHome);

    /// <summary>
    /// Finds out whether something was begun at an earlier time.
    /// </summary>
    public Task StartAsync() => LookForRestAsync();

    public async Task<EngineOffer> LookAsync(string? folder)
    {
        var installer = Installer;
        return await Task.Run(() =>
        {
            var chosen = folder is null ? installer : CreateInstaller(EngineInstaller.GetHomeIn(folder));
            return new EngineOffer(EnginePlace.Look(chosen, _list), _findCard());
        });
    }

    public void Start(string home)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        if (_isDisposed || _isDeleting || State == FetchState.Running)
        {
            return;
        }

        _audio.ChangeChanger(changer => changer with { EngineHome = IsSame(home, _usualHome) ? null : home });
        Run();
    }

    public void Continue()
    {
        if (!_isDisposed && !_isDeleting && State is FetchState.Paused or FetchState.Failed)
        {
            Run();
        }
    }

    public void Pause() => _stop?.Cancel();

    public async Task<bool> DeleteAsync()
    {
        if (_isDisposed || _isDeleting)
        {
            return false;
        }

        _isDeleting = true;
        Pause();
        await _run;
        var home = Installer.Home;
        (State, Problem, TimeLeft) = (FetchState.Deleting, FetchProblem.None, null);
        Tell();
        if (IsOwn)
        {
            // First of all: this ends the engine and forgets it.
            await _changer.RemoveEngineAsync();
        }

        var work = Task.Run(() => TryDelete(home));
        _work = work;
        var isGone = await work;
        if (isGone)
        {
            _audio.ChangeChanger(changer => changer with { EngineHome = null });
        }

        (_isDeleting, State) = (false, FetchState.None);
        await LookForRestAsync();
        return isGone;
    }

    /// <summary>
    /// Stops what is being done. What is there stays for the next start.
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        _timer.Stop();
        Pause();
    }

    /// <summary>
    /// Waits until nothing writes or deletes any more. Nothing of that needs the UI thread, so that may be blocked meanwhile.
    /// </summary>
    public Task StopAsync() => _work;

    /// <summary>Takes over how far it is. For the timer, and for tests.</summary>
    internal void Update()
    {
        InstallProgress latest;
        lock (_gate)
        {
            latest = _latest;
        }

        var now = _time.GetTimestamp();
        if (latest.Step != InstallStep.Downloading || (_samples.Count > 0 && latest.Done < _samples.Last().Bytes))
        {
            _samples.Clear();
        }
        else
        {
            _samples.Enqueue((now, latest.Done));
            while (_samples.Count > 2 && _time.GetElapsedTime(_samples.Peek().Time, now) > SpeedTime)
            {
                _samples.Dequeue();
            }
        }

        Progress = latest;
        TimeLeft = FindTimeLeft(now, latest);
        Tell();
    }

    private static bool IsSame(string path, string other) =>
        string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(other), StringComparison.OrdinalIgnoreCase);

    private TimeSpan? FindTimeLeft(long now, InstallProgress latest)
    {
        if (!_samples.TryPeek(out var first))
        {
            return null;
        }

        var passed = _time.GetElapsedTime(first.Time, now);
        var received = latest.Done - first.Bytes;
        return passed < ShortestSpeedTime || received <= 0 ? null : passed * ((double)(latest.Total - latest.Done) / received);
    }

    private EngineInstaller CreateInstaller(string home) => new(home, _list, _fetcher, _compile);

    private void Run()
    {
        var stop = new CancellationTokenSource();
        _stop = stop;
        _samples.Clear();
        lock (_gate)
        {
            _latest = Progress = Progress is { Step: InstallStep.Downloading, Total: > 0 } ? Progress : new(InstallStep.Downloading, 0, _list.DownloadBytes);
        }

        (State, Problem, TimeLeft) = (FetchState.Running, FetchProblem.None, null);
        _timer.Start();
        _run = RunAsync(Installer, stop);
        Tell();
    }

    private async Task RunAsync(EngineInstaller installer, CancellationTokenSource stop)
    {
        var work = Task.Run(() => FetchAsync(installer, stop.Token));
        _work = work;
        var (engine, problem) = await work;
        if (_isDisposed)
        {
            return;
        }

        _stop = null;
        var isStopped = engine is null && stop.IsCancellationRequested;
        stop.Dispose();
        var isUsed = engine is not null && await _changer.UseEngineAsync(engine);
        _timer.Stop();
        (State, Problem, TimeLeft) = (isUsed ? FetchState.None : isStopped ? FetchState.Paused : FetchState.Failed, problem, null);
        await LookForRestAsync();
    }

    // In the background. No engine and no problem say that it was stopped.
    private async Task<(string? Engine, FetchProblem Problem)> FetchAsync(EngineInstaller installer, CancellationToken cancellation)
    {
        try
        {
            return (await installer.InstallAsync(Note, cancellation).ConfigureAwait(false), FetchProblem.None);
        }
        catch (OperationCanceledException)
        {
            return (null, FetchProblem.None);
        }
        catch (FetchException exception)
        {
            _log($"The engine could not be fetched: {exception.Message}");
            return (null, exception.Problem);
        }
    }

    private bool TryDelete(string home)
    {
        try
        {
            EngineInstaller.Delete(home);
            return true;
        }
        catch (FetchException exception)
        {
            _log($"The engine that was fetched could not be deleted: {exception.Message}");
            return false;
        }
    }

    private void Note(InstallProgress progress)
    {
        lock (_gate)
        {
            _latest = progress;
        }
    }

    private async Task LookForRestAsync()
    {
        var installer = Installer;
        var (state, bytes) = await Task.Run(() => (installer.Look(), installer.GetDownloadedBytes()));
        if (_isDisposed || State is FetchState.Running or FetchState.Deleting)
        {
            // Something else has begun since.
            return;
        }

        var isLeft = state == InstallState.Unfinished || (state == InstallState.Finished && !IsOwn);
        Progress = isLeft ? new(InstallStep.Downloading, state == InstallState.Finished ? _list.DownloadBytes : bytes, _list.DownloadBytes) : default;
        State = State == FetchState.Failed ? FetchState.Failed : isLeft ? FetchState.Paused : FetchState.None;
        Tell();
    }

    private void Tell() => Changed?.Invoke(this, EventArgs.Empty);
}
