using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.Lab;

/// <summary>
/// The part of <c>audio-soak --library</c> that plays files: sounds of a library in random order, from a
/// fixed seed, overlapping, some repeated, stopped or paused. Every few minutes it also empties and refills
/// the cache, because loading allocates memory in large pieces. In the end every voice must have ended.
/// </summary>
internal sealed class LibrarySoak : IAsyncDisposable
{
    /// <summary>
    /// The highest peak of all library sounds together. The test tones go on at their own level, and this far
    /// below them (42 dB) even the abrupt start of a sound is no glitch to the analyzer. So a gap still shows
    /// in the tones, and the outputs get no louder than without the library.
    /// </summary>
    public const double TotalDbfs = -72;

    private const int MaxTogether = 12;
    private const int Seed = 20260;

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(5);

    // A long sound does not play to its end, or there would soon be no room for others.
    private static readonly TimeSpan LongestPlay = TimeSpan.FromSeconds(15);

    // The first one early, so that a soak of ten minutes has one too.
    private static readonly TimeSpan FirstReload = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ReloadInterval = TimeSpan.FromMinutes(10);

    private readonly LabLibrary _library;
    private readonly AudioEngine _engine;
    private readonly List<SoundId> _sounds;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _random = new(Seed);

    // Voices whose end was reported and not yet matched with one that was started. The report can come first.
    private readonly ConcurrentDictionary<VoiceId, VoiceEndReason> _ended = new();

    // Used by the loop, and by FinishAsync once the loop has ended.
    private readonly SortedDictionary<VoiceEndReason, int> _reasons = [];
    private readonly List<Playing> _playing = [];
    private readonly List<(Task<SoundPlayResult> Result, Plan Plan)> _loading = [];
    private int _started;
    private int _loops;
    private int _pauses;
    private int _reloads;
    private int _startedAfterLoading;
    private int _notStartedAfterLoading;
    private int _failed;

    private readonly Task _run;

    private LibrarySoak(LabLibrary library, AudioEngine engine, List<SoundId> sounds)
    {
        _library = library;
        _engine = engine;
        _sounds = sounds;
        engine.EventRaised += OnEngineEvent;
        _run = Task.Run(RunAsync);
    }

    /// <summary>Loads the library's sounds, before anything plays.</summary>
    /// <returns>The sounds that can be played.</returns>
    /// <exception cref="LabUsageException">There are none.</exception>
    public static async Task<List<SoundId>> LoadAsync(LabLibrary library, TextWriter output)
    {
        var sounds = library.Library.Snapshot.Sounds;
        var results = await library.Cache.PreloadAsync(sounds.Select(sound => sound.Id));

        // Those that found no room are loaded when they are played.
        var playable = sounds
            .Where((_, index) => results[index].Outcome is SoundLoadOutcome.Loaded or SoundLoadOutcome.NoRoom)
            .Select(sound => sound.Id)
            .ToList();
        if (playable.Count == 0)
        {
            throw new LabUsageException("The library has no sound that can be played.");
        }

        var loadedMb = library.Cache.GetStatistics().LoadedBytes / (double)(1 << 20);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"library:    {playable.Count} of {sounds.Length} sounds can be played, {loadedMb:0.0} MB loaded; up to {MaxTogether} at once, together at or below {TotalDbfs} dBFS"));
        return playable;
    }

    /// <summary>Starts playing.</summary>
    public static LibrarySoak Start(LabLibrary library, AudioEngine engine, List<SoundId> sounds) => new(library, engine, sounds);

    /// <summary>Stops the sounds, waits for the last ones to end and prints what was played.</summary>
    /// <returns>Whether every sound could be played and every voice ended.</returns>
    public async Task<bool> FinishAsync(TextWriter output)
    {
        await _stopping.CancelAsync();
        await _run;
        foreach (var sound in _sounds)
        {
            _library.Player.Stop(sound);
        }

        var waited = Stopwatch.StartNew();
        while (_playing.Count + _loading.Count > 0 && waited.Elapsed < EndLimit)
        {
            await Task.Delay(Tick);
            Collect();
        }

        var reasons = string.Join(", ", _reasons.Select(reason => $"{reason.Value} {reason.Key}"));
        output.WriteLine(
            $"{"library",-11} {_started} voices started ({_loops} repeating, {_pauses} paused and resumed); ended: {(reasons.Length == 0 ? "none" : reasons)}; " +
            $"not ended: {_playing.Count}; failed to play: {_failed}");
        output.WriteLine(
            $"{string.Empty,-11} cache emptied and loaded again {_reloads}x; asked for while loading: {_startedAfterLoading} started, {_notStartedAfterLoading} not in time" +
            (_loading.Count == 0 ? string.Empty : $", {_loading.Count} still loading"));
        return _playing.Count == 0 && _ended.IsEmpty && _failed == 0;
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        await _run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _engine.EventRaised -= OnEngineEvent;
        _stopping.Dispose();
    }

    private async Task RunAsync()
    {
        var nextStart = TimeSpan.Zero;
        var nextReload = FirstReload;
        while (!_stopping.IsCancellationRequested)
        {
            var now = _clock.Elapsed;
            if (now >= nextReload)
            {
                nextReload += ReloadInterval;
                Reload();
            }

            Collect();
            foreach (var playing in _playing)
            {
                Act(playing, now);
            }

            if (now >= nextStart && _playing.Count + _loading.Count < MaxTogether)
            {
                nextStart = now + Between(0.1, 0.6);
                PlayOne();
            }

            await Task.Delay(Tick, _stopping.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    // Without a budget, nothing stays in the cache. What plays goes on.
    private void Reload()
    {
        var budget = _library.Cache.MemoryBudgetBytes;
        _library.Cache.MemoryBudgetBytes = 0;
        _library.Cache.MemoryBudgetBytes = budget;
        _ = _library.Cache.PreloadAsync(_sounds);
        _reloads++;
    }

    private void PlayOne()
    {
        // Always the same number of draws, so that the choices depend on the seed alone.
        var id = _sounds[_random.Next(_sounds.Count)];
        var outputs = (AudioOutputs)_random.Next(1, 4);
        var loop = _random.Next(4) == 0;
        var isStopped = _random.Next(3) == 0;
        var stopAfter = Between(0.5, 10);
        var isPaused = _random.Next(4) == 0;
        var pauseAfter = Between(0.1, 1);
        var pauseFor = Between(0.2, 2);

        var plan = new Plan(loop, loop || isStopped ? stopAfter : LongestPlay, isPaused ? pauseAfter : null, pauseFor);
        var result = _library.Player.Play(id, outputs, loop, LevelOf(id));
        if (result.Later is { } later)
        {
            _loading.Add((later, plan));
        }
        else
        {
            Add(result, plan);
        }
    }

    // Brings a sound's peak down to its share of the total. It never raises one.
    private float LevelOf(SoundId id)
    {
        if (!_library.Library.Snapshot.TryGetSound(id, out var sound))
        {
            return 0f;
        }

        // An unmeasured sound counts as the loudest the decoder lets through.
        var peak = sound.Analysis is not { } analysis ? AudioEngine.MaxGain
            : analysis.TruePeakDbtp is { } dbtp ? ToneGenerator.DbfsToLinear(dbtp)
            : 0f;
        var played = peak * LabLibrary.GainOf(sound);
        var share = ToneGenerator.DbfsToLinear(TotalDbfs) / MaxTogether;
        return played <= share ? 1f : share / played;
    }

    private void Add(SoundPlayResult result, Plan plan)
    {
        if (result.Outcome == SoundPlayOutcome.Started)
        {
            _started++;
            _loops += plan.Loop ? 1 : 0;
            _playing.Add(new Playing(result.Voice, plan, _clock.Elapsed));
        }
        else if (result.Refusal != PlayRefusal.NoOutput)
        {
            // With its output away, as while a headset is unplugged, a sound has nowhere to play.
            _failed++;
        }
    }

    private void Collect()
    {
        for (var i = _loading.Count - 1; i >= 0; i--)
        {
            var (task, plan) = _loading[i];
            if (!task.IsCompleted)
            {
                continue;
            }

            _loading.RemoveAt(i);
            if (task.Result.Outcome is SoundPlayOutcome.LoadedTooLate or SoundPlayOutcome.Cancelled)
            {
                _notStartedAfterLoading++;
                continue;
            }

            _startedAfterLoading += task.Result.Outcome == SoundPlayOutcome.Started ? 1 : 0;
            Add(task.Result, plan);
        }

        _playing.RemoveAll(playing =>
        {
            if (!_ended.TryRemove(playing.Voice, out var reason))
            {
                return false;
            }

            _reasons[reason] = _reasons.GetValueOrDefault(reason) + 1;
            return true;
        });
    }

    private void Act(Playing playing, TimeSpan now)
    {
        var elapsed = now - playing.Started;
        var plan = playing.Plan;
        if (elapsed >= plan.StopAfter)
        {
            // Again and again until it has ended, which changes nothing.
            _engine.StopSound(playing.Voice);
        }
        else if (!playing.IsPaused && elapsed >= plan.PauseAfter)
        {
            playing.IsPaused = true;
            _engine.PauseSound(playing.Voice);
        }
        else if (playing is { IsPaused: true, IsResumed: false } && elapsed >= plan.PauseAfter + plan.PauseFor)
        {
            playing.IsResumed = true;
            _pauses++;
            _engine.ResumeSound(playing.Voice);
        }
    }

    private TimeSpan Between(double minSeconds, double maxSeconds) =>
        TimeSpan.FromSeconds(minSeconds + (_random.NextDouble() * (maxSeconds - minSeconds)));

    private void OnEngineEvent(object? sender, EngineEvent engineEvent)
    {
        // The test tones are not the player's.
        if (engineEvent.Kind == EngineEventKind.VoiceEnded && _library.Player.TryGetSound(engineEvent.Tag, out _))
        {
            _ended[engineEvent.Voice] = engineEvent.Reason;
        }
    }

    // What to do with a voice, in time since it started.
    private sealed record Plan(bool Loop, TimeSpan StopAfter, TimeSpan? PauseAfter, TimeSpan PauseFor);

    private sealed class Playing(VoiceId voice, Plan plan, TimeSpan started)
    {
        public VoiceId Voice => voice;

        public Plan Plan => plan;

        public TimeSpan Started => started;

        public bool IsPaused { get; set; }

        public bool IsResumed { get; set; }
    }
}
