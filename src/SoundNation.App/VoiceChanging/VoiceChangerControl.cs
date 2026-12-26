using System.Collections.Immutable;
using Avalonia.Threading;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Audio.VoiceChanging;
using SoundNation.Core.Settings;
using SoundNation.Core.VoiceChanging;
using SoundNation.Core.Workers;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// The voice changer of the app: keeps its engine running for as long as it is needed, with the voice that the settings say.
/// </summary>
/// <remarks>
/// <para>What is wanted is only in the settings, so a profile or a hotkey changes it like the page does. That the real voice is not heard
/// while the changer is on is not up to this class but to <see cref="AudioControl"/>, which follows the same settings.</para>
/// <para>On the UI thread only. All that takes time runs in the background.</para>
/// </remarks>
internal sealed class VoiceChangerControl : IVoiceChanging, IDisposable
{
    /// <summary>How many times the engine is started again by itself within <see cref="RestartTime"/>.</summary>
    internal const int MaxRestarts = 3;

    // A piece is 0.1 seconds, and the graphics card has a little more than half of that for it.
    private static readonly VoiceChangerTiming ShortTiming = new(Piece: 10, Allowance: 6);
    private static readonly VoiceChangerTiming UsualTiming = new();

    private static readonly TimeSpan RestartTime = TimeSpan.FromMinutes(10);

    // Between two gaps the user should not read that all is well.
    private static readonly TimeSpan GapTime = TimeSpan.FromSeconds(10);

    private readonly IAudioEngine _engine;
    private readonly SettingsService _settings;
    private readonly AudioControl _audio;
    private readonly VoiceLibrary _library;
    private readonly IEngineCage _cage;
    private readonly Action<string> _log;
    private readonly TimeProvider _time;
    private readonly UiRefresh _statusRefresh;
    private readonly DispatcherTimer _coolDown = new() { Interval = TimeSpan.FromMinutes(10) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = AudioControl.SaveDelay };
    private readonly DispatcherTimer _gapTimer = new() { Interval = GapTime };
    private readonly Queue<long> _restarts = [];

    // The engine that runs, or did until it failed.
    private Running? _running;

    // Ends of engines that are not over yet.
    private Task _ending = Task.CompletedTask;

    // What is done with folders of engines and is not over yet, and the one that is opened and not in the settings yet.
    private Task _caging = Task.CompletedTask;
    private string? _opening;

    // What a slider was moved to and is not saved yet.
    private (string Voice, VoiceTuning Tuning)? _moved;

    // What the user was told last about who is heard. None while nobody is heard any more and that was not told: the voice is on its way.
    private VoiceCue? _lastCue;
    private View _shown;

    // The changed voice came too late just now. The first is set on any thread.
    private volatile bool _hasStalled;
    private bool _hasGaps;
    private bool _isStarted;
    private bool _areVoicesLoaded;
    private bool _isPreparing;
    private bool _isDisposed;

    /// <param name="engine">The audio engine.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="audio">Decides whether the microphone or the changed voice is heard, by the same settings.</param>
    /// <param name="library">The voices.</param>
    /// <param name="cage">Runs the engine.</param>
    /// <param name="log">Records an event. It never gets a name or a path of the user's.</param>
    /// <param name="time">The clock.</param>
    public VoiceChangerControl(
        IAudioEngine engine,
        SettingsService settings,
        AudioControl audio,
        VoiceLibrary library,
        IEngineCage cage,
        Action<string> log,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(cage);
        ArgumentNullException.ThrowIfNull(log);

        _engine = engine;
        _settings = settings;
        _audio = audio;
        _library = library;
        _cage = cage;
        _log = log;
        _time = time ?? TimeProvider.System;

        // Who starts with a changed voice is silent at first, and hears when that is over.
        _lastCue = IsOn ? VoiceCue.Lost : VoiceCue.Real;
        _shown = Look();
        _statusRefresh = new(OnStatusChanged);
        _coolDown.Tick += (_, _) => EndCoolDown();
        _saveTimer.Tick += (_, _) => SaveSlider();
        _gapTimer.Tick += (_, _) => EndGaps();
        settings.Changed += OnSettingsChanged;
        engine.EventRaised += OnEngineEvent;
    }

    public event EventHandler? Changed;

    public event EventHandler<VoiceCue>? Cue;

    public VoiceChangingState State => Look().State;

    public VoiceChangingProblem Problem => Look().Problem;

    public bool HasGaps => Look().HasGaps;

    public bool IsOn => Wanted.IsOn;

    public bool CanBeOn => EngineFolder is not null && Voice is not null;

    public string? EngineFolder => string.IsNullOrWhiteSpace(Wanted.Engine) ? null : Wanted.Engine;

    public ImmutableArray<StoredVoice> Voices { get; private set; } = [];

    public StoredVoice? Voice => Wanted.Voice is { } id ? Voices.FirstOrDefault(voice => voice.Id == id) : null;

    public VoiceTuning Tuning => Voice is { } voice ? TuningOf(voice) : VoiceTuning.Default;

    public bool HasShortDelay => Wanted.HasShortDelay;

    public bool KeepsReady => Wanted.KeepsReady;

    /// <summary>Gets a value indicating whether an engine runs, for tests.</summary>
    internal bool IsLoaded => _running is not null;

    /// <summary>Gets a value indicating whether an engine that is not needed now ends soon, for tests.</summary>
    internal bool IsCoolingDown => _coolDown.IsEnabled;

    // Otherwise it is only kept for a while, for a user who goes back and forth.
    private bool IsNeeded => _audio.IsMicrophoneOn && (IsOn || KeepsReady);

    private VoiceChangerSettings Wanted => _settings.Current.Audio.Changer;

    /// <summary>
    /// Reads the voices, and starts the engine if it is wanted.
    /// </summary>
    /// <returns>A task that ends when the voices are known.</returns>
    public async Task StartAsync()
    {
        _isStarted = true;
        await LoadVoicesAsync();
        _areVoicesLoaded = true;
        Follow();
    }

    public void SetOn(bool on)
    {
        if (on && !CanBeOn)
        {
            return;
        }

        ForgetFailure();
        _audio.ChangeChanger(changer => changer with { On = on });
        Follow();
    }

    public void Retry()
    {
        ForgetFailure();
        Follow();
    }

    public async Task<bool> UseEngineAsync(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (_isPreparing || _isDisposed)
        {
            return false;
        }

        _isPreparing = true;
        _opening = folder;
        Tell();
        var before = EngineFolder;
        try
        {
            // Also if it is open already: an app that was ended in the middle of this has left a part of it closed.
            await RunCageAsync(cage => cage.Open(folder));
        }
        catch (EngineException exception)
        {
            _log($"The voice changer's engine was not taken. {exception.Message}");
            (_isPreparing, _opening) = (false, null);
            Tell();
            return false;
        }

        (_isPreparing, _opening) = (false, null);
        if (_isDisposed)
        {
            return false;
        }

        ForgetFailure();
        _audio.ChangeChanger(changer => changer with { Engine = folder });
        Follow();
        if (before is not null && !string.Equals(before, folder, StringComparison.OrdinalIgnoreCase))
        {
            await CloseAsync(before, deletes: false);
        }

        return true;
    }

    public async Task RemoveEngineAsync()
    {
        if (EngineFolder is not { } folder || _isPreparing)
        {
            return;
        }

        _audio.ChangeChanger(changer => changer with { Engine = null, On = false }, mutesRealVoice: true);
        Follow();
        await CloseAsync(folder, deletes: true);
    }

    public void Choose(string id)
    {
        if (Voices.Any(voice => voice.Id == id))
        {
            SaveSlider();
            ForgetFailure();
            _audio.ChangeChanger(changer => changer with { Voice = id });
            Follow();
        }
    }

    public void Tune(VoiceTuning tuning)
    {
        if (Voice is not { } voice)
        {
            return;
        }

        if (_moved is { } moved && moved.Voice != voice.Id)
        {
            // A profile has brought another voice since.
            SaveSlider();
        }

        _moved = (voice.Id, tuning.Clamp());
        _saveTimer.Stop();
        _saveTimer.Start();
        Follow();
    }

    public async Task<int> AddAsync(ImmutableArray<NewVoice> voices, IProgress<double>? progress, CancellationToken cancellation)
    {
        var total = Math.Max(1, voices.Sum(voice => voice.Bytes));
        var done = 0L;
        var added = new List<StoredVoice>();
        foreach (var voice in voices)
        {
            var before = done;
            var part = progress is null ? null : new Part(share => progress.Report(Math.Min(1, (before + (share * voice.Bytes)) / total)));
            try
            {
                added.Add(await _library.AddAsync(voice, part, cancellation));
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _log($"A voice could not be copied: {AppLog.Describe(exception)}.");
            }

            done += voice.Bytes;
        }

        await LoadVoicesAsync();
        if (Voice is null && !_isDisposed && added.Find(voice => Voices.Any(other => other.Id == voice.Id)) is { } first)
        {
            _audio.ChangeChanger(changer => changer with { Voice = first.Id });
        }

        Follow();
        return added.Count;
    }

    public bool Rename(string id, string name)
    {
        try
        {
            _library.Rename(id, name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log($"A voice could not get another name: {AppLog.Describe(exception)}.");
            return false;
        }

        Voices = _library.Load();
        Follow();
        return true;
    }

    public async Task<bool> RemoveAsync(string id)
    {
        SaveSlider();
        _audio.ChangeChanger(
            changer => changer.Voice == id ? changer with { Voice = null, On = false } : changer,
            mutesRealVoice: true);
        Voices = Voices.RemoveAll(voice => voice.Id == id);
        if (_running?.Voice == id)
        {
            // It may still have the files open.
            End();
        }

        Follow();
        await _ending;
        var isGone = true;
        try
        {
            await Task.Run(() => _library.Remove(id));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log($"A voice could not be deleted: {AppLog.Describe(exception)}.");
            isGone = false;
        }

        if (isGone)
        {
            _audio.ChangeChanger(changer => changer with { Tunings = changer.Tunings.Remove(id) });
        }

        await LoadVoicesAsync();
        Follow();
        return isGone;
    }

    public void SetShortDelay(bool isShort)
    {
        _audio.ChangeChanger(changer => changer with { ShortDelay = isShort });
        Follow();
    }

    public void SetKeepsReady(bool keeps)
    {
        _audio.ChangeChanger(changer => changer with { KeepReady = keeps });
        Follow();
    }

    /// <summary>
    /// Saves what is not saved yet and lets go of the engine. <see cref="StopAsync"/> waits for its end.
    /// </summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        SaveSlider();
        _isDisposed = true;
        _settings.Changed -= OnSettingsChanged;
        _engine.EventRaised -= OnEngineEvent;
        _statusRefresh.Dispose();
        _coolDown.Stop();
        _saveTimer.Stop();
        _gapTimer.Stop();
        End();
        if (_opening is { } folder && !string.Equals(folder, EngineFolder, StringComparison.OrdinalIgnoreCase))
        {
            // Nobody would remember that it is open.
            _ = CloseAsync(folder, deletes: false);
        }
    }

    /// <summary>
    /// Waits until the engine that <see cref="Dispose"/> let go of has ended, and until no folder is half opened or closed. Nothing of that
    /// needs the UI thread, so that may be blocked meanwhile.
    /// </summary>
    public Task StopAsync() => Task.WhenAll(_ending, _caging);

    private static bool CanStartAgain(VoiceChangerProblem problem) =>
        problem is VoiceChangerProblem.Engine or VoiceChangerProblem.NoAnswer or VoiceChangerProblem.Memory or VoiceChangerProblem.GraphicsCard;

    // The user wants something, so it is worth another try.
    private void ForgetFailure()
    {
        _restarts.Clear();
        if (_running?.Changer.Status.State == VoiceChangerState.Failed)
        {
            _running.Used = null;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Follow();

    // On a thread of the audio engine.
    private void OnEngineEvent(object? sender, EngineEvent e)
    {
        if (e.Kind is EngineEventKind.VoiceBusStalled or EngineEventKind.VoiceBusNotResponding)
        {
            _hasStalled = true;
            _statusRefresh.Request();
        }
    }

    /// <summary>Ends an engine that was not needed for a while. For the timer, and for tests.</summary>
    internal void EndCoolDown()
    {
        _coolDown.Stop();
        End();
    }

    /// <summary>Forgets that parts of the voice were missing, unless they still are. For the timer, and for tests.</summary>
    internal void EndGaps()
    {
        if (_engine.GetStatistics().VoiceBus.State != VoiceBusState.ExternalStalled)
        {
            _gapTimer.Stop();
            _hasGaps = false;
            Tell();
        }
    }

    private void OnStatusChanged()
    {
        if (_hasStalled)
        {
            // While it loads, nothing can come from it.
            _hasStalled = false;
            _hasGaps = State == VoiceChangingState.Ready;
            _gapTimer.Stop();
            _gapTimer.IsEnabled = _hasGaps;
        }

        if (_running is { } running && running.Changer.Status is { State: VoiceChangerState.Failed } status && running.WasReady && CanStartAgain(status.Problem))
        {
            // The user is silent and may not look at the window, so they are told before it is tried again.
            running.WasReady = false;
            Tell();
            var now = _time.GetTimestamp();
            while (_restarts.TryPeek(out var oldest) && _time.GetElapsedTime(oldest, now) > RestartTime)
            {
                _restarts.Dequeue();
            }

            if (IsNeeded && _restarts.Count < MaxRestarts)
            {
                _restarts.Enqueue(now);
                _log("The voice changer's engine is started again.");
                running.Used = null;
            }
        }

        Follow();
    }

    // Starts, changes or ends the engine as the settings want it.
    private void Follow()
    {
        if (_isDisposed || !_isStarted || !_areVoicesLoaded)
        {
            Tell();
            return;
        }

        // One that failed is not worth keeping for a while.
        var isKept = IsNeeded || (_running is { } running && running.Changer.Status.State != VoiceChangerState.Failed);
        if (isKept && _audio.IsMicrophoneOn && EngineFolder is { } folder && Voice is { } voice)
        {
            Use(folder, voice);
        }
        else
        {
            End();
        }

        if (_running is null || IsNeeded)
        {
            _coolDown.Stop();
        }
        else if (!_coolDown.IsEnabled)
        {
            _coolDown.Start();
        }

        Tell();
    }

    private void Use(string folder, StoredVoice voice)
    {
        var timing = Wanted.HasShortDelay ? ShortTiming : UsualTiming;
        if (_running is { } other && (other.Folder != folder || other.Timing != timing))
        {
            End();
        }

        if (_running is null)
        {
            _running = Begin(folder, timing);
            _engine.SetExternalVoiceTransport(_running.Changer);
        }

        var tuning = TuningOf(voice);
        var wanted = new ChangedVoice(voice.Model, voice.Index)
        {
            Pitch = tuning.Pitch,
            Formant = tuning.Formant,
            IndexRate = voice.Index is null ? 0 : tuning.IndexRate,
            VolumeRate = tuning.VolumeRate,
        };
        if (_running.Used != wanted)
        {
            _running.Used = wanted;
            _running.Voice = voice.Id;
            _running.StartProblem = VoiceChangingProblem.None;
            _running.Changer.Use(wanted);
        }
    }

    private Running Begin(string folder, VoiceChangerTiming timing)
    {
        Running? running = null;
        var changer = new VoiceChanger(Start, timing, line => _log(WithoutPaths(line, folder)), _time);
        running = new(folder, timing, changer);
        changer.StatusChanged += _statusRefresh.Request;
        return running;

        IWorkerProcess Start()
        {
            try
            {
                return _cage.Start(folder);
            }
            catch (EngineException exception)
            {
                running!.StartProblem = exception.Problem;
                throw;
            }
        }
    }

    // The engine prints what it likes.
    private static string WithoutPaths(string line, string folder)
    {
        foreach (var path in new[] { folder, AppContext.BaseDirectory.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) })
        {
            if (path.Length > 3)
            {
                line = line.Replace(path, "...", StringComparison.OrdinalIgnoreCase)
                    .Replace(path.Replace('\\', '/'), "...", StringComparison.OrdinalIgnoreCase)
                    .Replace(path.Replace(@"\", @"\\", StringComparison.Ordinal), "...", StringComparison.OrdinalIgnoreCase);
            }
        }

        return line;
    }

    private void End()
    {
        if (_running is not { } running)
        {
            return;
        }

        _running = null;
        _coolDown.Stop();
        running.Changer.StatusChanged -= _statusRefresh.Request;
        _engine.SetExternalVoiceTransport(null);
        _ending = Task.WhenAll(_ending, Task.Run(running.Changer.Dispose));
    }

    // After the process that uses it has ended.
    private Task CloseAsync(string folder, bool deletes) => RunCageAsync(
        cage =>
        {
            try
            {
                cage.Close(folder);
                if (deletes)
                {
                    cage.Delete();
                }
            }
            catch (EngineException exception)
            {
                _log($"The voice changer's engine was not cleared away. {exception.Message}");
            }
        },
        Task.WhenAll(_ending, _caging));

    private Task RunCageAsync(Action<IEngineCage> action, Task? after = null)
    {
        // Without a step on the UI thread: quitting blocks that, and waits for this.
        var task = Task.Run(async () =>
        {
            await (after ?? Task.CompletedTask).ConfigureAwait(false);
            action(_cage);
        });
        _caging = Task.WhenAll(_caging, Task.WhenAny(task));
        return task;
    }

    private async Task LoadVoicesAsync()
    {
        try
        {
            Voices = await Task.Run(_library.Load);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log($"The voices could not be read: {AppLog.Describe(exception)}.");
        }
    }

    private VoiceTuning TuningOf(StoredVoice voice) =>
        _moved is { } moved && moved.Voice == voice.Id ? moved.Tuning
        : Wanted.Tunings.TryGetValue(voice.Id, out var own) ? own.Resolve(voice.Tuning)
        : voice.Tuning;

    private void SaveSlider()
    {
        _saveTimer.Stop();
        if (_moved is { } moved && !_isDisposed)
        {
            _moved = null;
            _audio.ChangeChanger(changer => changer with
            {
                Tunings = changer.Tunings.SetItem(moved.Voice, (changer.Tunings.GetValueOrDefault(moved.Voice) ?? new()).With(moved.Tuning)),
            });
        }
    }

    private View Look()
    {
        var (state, problem) = LookAtState();
        return new(state, problem, _hasGaps && state == VoiceChangingState.Ready, Wanted, Voices, Tuning, _audio.IsMicrophoneOn);
    }

    private (VoiceChangingState State, VoiceChangingProblem Problem) LookAtState()
    {
        if (_isPreparing)
        {
            return (VoiceChangingState.PreparingEngine, default);
        }

        if (EngineFolder is null)
        {
            return (VoiceChangingState.NoEngine, default);
        }

        if (!_areVoicesLoaded)
        {
            return (IsOn ? VoiceChangingState.Starting : VoiceChangingState.Off, default);
        }

        if (Voice is null)
        {
            return IsOn ? (VoiceChangingState.Failed, VoiceChangingProblem.VoiceMissing) : (VoiceChangingState.NoVoice, default);
        }

        if (!IsOn || !_audio.IsMicrophoneOn)
        {
            return (VoiceChangingState.Off, default);
        }

        return _running?.Changer.Status switch
        {
            { State: VoiceChangerState.Ready } => (VoiceChangingState.Ready, default),
            { State: VoiceChangerState.Loading } => (VoiceChangingState.Loading, default),
            { State: VoiceChangerState.Failed } status => (VoiceChangingState.Failed, Describe(status.Problem)),
            _ => (VoiceChangingState.Starting, default),
        };
    }

    private VoiceChangingProblem Describe(VoiceChangerProblem problem) => problem switch
    {
        VoiceChangerProblem.Engine when _running is { StartProblem: not VoiceChangingProblem.None and var other } => other,
        VoiceChangerProblem.GraphicsCard => VoiceChangingProblem.GraphicsCard,
        VoiceChangerProblem.Memory => VoiceChangingProblem.Memory,
        VoiceChangerProblem.NoAnswer => VoiceChangingProblem.NoAnswer,
        VoiceChangerProblem.FileUnreadable => VoiceChangingProblem.VoiceMissing,
        VoiceChangerProblem.Voice => VoiceChangingProblem.Voice,
        VoiceChangerProblem.Index => VoiceChangingProblem.Index,
        _ => VoiceChangingProblem.Engine,
    };

    // Tells everybody what is different now.
    private void Tell()
    {
        var view = Look();
        if (view.State == VoiceChangingState.Ready)
        {
            _running!.WasReady = true;
        }
        else
        {
            _hasGaps = false;
            _gapTimer.Stop();
        }

        VoiceCue? cue = !_audio.IsMicrophoneOn ? null
            : !IsOn ? VoiceCue.Real
            : view.State == VoiceChangingState.Ready ? VoiceCue.Changed
            : view.State == VoiceChangingState.Failed ? VoiceCue.Lost
            : null;
        var isNews = cue is not null && cue != _lastCue;
        _lastCue = cue ?? (_lastCue == VoiceCue.Real && IsOn && _audio.IsMicrophoneOn ? null : _lastCue);
        if (view != _shown)
        {
            _shown = view;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        if (isNews)
        {
            Cue?.Invoke(this, cue!.Value);
        }
    }

    /// <summary>All that others see of this.</summary>
    private readonly record struct View(
        VoiceChangingState State,
        VoiceChangingProblem Problem,
        bool HasGaps,
        VoiceChangerSettings Settings,
        ImmutableArray<StoredVoice> Voices,
        VoiceTuning Tuning,
        bool IsMicrophoneOn);

    /// <summary>An engine that runs.</summary>
    private sealed class Running(string folder, VoiceChangerTiming timing, VoiceChanger changer)
    {
        private volatile VoiceChangingProblem _startProblem;

        public string Folder => folder;

        public VoiceChangerTiming Timing => timing;

        public VoiceChanger Changer => changer;

        /// <summary>Gets or sets what it was told to use last, or <see langword="null"/> to tell it again.</summary>
        public ChangedVoice? Used { get; set; }

        /// <summary>Gets or sets the ID of the voice of <see cref="Used"/>.</summary>
        public string? Voice { get; set; }

        /// <summary>Gets or sets a value indicating whether it was ready since it started last.</summary>
        public bool WasReady { get; set; }

        /// <summary>Gets or sets why its process did not start, from any thread.</summary>
        public VoiceChangingProblem StartProblem
        {
            get => _startProblem;
            set => _startProblem = value;
        }
    }

    // In the order it is told, on the thread that copies.
    private sealed class Part(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
