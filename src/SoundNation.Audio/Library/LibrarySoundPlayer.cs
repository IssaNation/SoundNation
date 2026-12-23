using SoundNation.Audio.Mixing;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.Audio.Library;

/// <summary>
/// Plays the library's sounds through the engine: of each one the part that its trim leaves, at the gain that its own
/// volume, its loudness and the sound settings ask for.
/// </summary>
/// <remarks>
/// <para>All members can be called from any thread, and none waits for a file or for audio.</para>
/// <para><b>A sound that is not in memory</b> is loaded before all others and starts by itself if that takes
/// no longer than <see cref="StartLimit"/>. After that it stays silent: a sound that comes long after the
/// key press is worse than none, and the next press plays it at once. Until then, stopping the sound or
/// asking for it again takes the first request back, so one sound never starts twice at once.</para>
/// <para><b>Which sound a voice is:</b> the player gives each sound it plays a number and passes it to the
/// engine as <see cref="PlayOptions.Tag"/>. So the voices of <see cref="IAudioEngine.GetVoices"/> and the
/// events of <see cref="IAudioEngine.EventRaised"/> name their sound themselves (<see cref="TryGetSound"/>),
/// also when a sound ends before <see cref="Play"/> has returned. The numbers start at 1; a preview has the
/// same one with a minus. Whoever else plays
/// something on the same engine must leave its tag at 0.</para>
/// </remarks>
public sealed class LibrarySoundPlayer : IDisposable
{
    /// <summary>How long after it was asked for a sound may still start by itself.</summary>
    public static readonly TimeSpan StartLimit = TimeSpan.FromMilliseconds(500);

    private readonly SoundLibrary _library;
    private readonly SoundCache _cache;
    private readonly IAudioEngine _engine;
    private readonly TimeProvider _clock;
    private volatile SoundSettings _settings;

    // Guards everything below it. Sounds are started and stopped under it too, so that a stop finds either
    // the request or the voice. The cache, the engine and the library never call back with a lock held.
    private readonly Lock _gate = new();
    private readonly Dictionary<(SoundId Id, bool IsPreview), Request> _loading = [];

    // A sound's tag is its place in the list plus one.
    private readonly List<SoundId> _sounds = [];
    private readonly Dictionary<SoundId, long> _tags = [];

    // The numbers that the callers gave to what plays.
    private readonly Dictionary<VoiceId, long> _starts = [];

    /// <summary>
    /// Creates a player. Dispose it before the cache.
    /// </summary>
    /// <param name="library">The library with the sounds.</param>
    /// <param name="cache">The cache of the same library.</param>
    /// <param name="engine">The engine to play on. It may be started and stopped at any time.</param>
    /// <param name="settings">How loud to play.</param>
    public LibrarySoundPlayer(SoundLibrary library, SoundCache cache, IAudioEngine engine, SoundSettings settings)
        : this(library, cache, engine, settings, TimeProvider.System)
    {
    }

    internal LibrarySoundPlayer(SoundLibrary library, SoundCache cache, IAudioEngine engine, SoundSettings settings, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);
        _library = library;
        _cache = cache;
        _engine = engine;
        _settings = settings;
        _clock = clock;
        library.Changed += OnLibraryChanged;
    }

    /// <summary>
    /// Gets or sets the settings for the loudness of sounds. They apply to sounds started from now on.
    /// </summary>
    public SoundSettings Settings
    {
        get => _settings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _settings = value;
        }
    }

    /// <summary>
    /// Plays a sound. Returns at once, also when the sound has to be loaded first.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="outputs">Who hears it.</param>
    /// <param name="loop">Whether it repeats until it is stopped.</param>
    /// <param name="level">A linear level from 0 to 1 on top of the sound's own gain, to play it quieter this once.</param>
    /// <param name="stops">What stops when it starts, the sounds asked for before it that are still being loaded included.
    /// If it does not start, nothing does.</param>
    /// <param name="start">A number of the caller's for this one time, to know the voice by; see <see cref="GetStart"/>.</param>
    /// <returns>What happened.</returns>
    public SoundPlayResult Play(
        SoundId id,
        AudioOutputs outputs = AudioOutputs.Both,
        bool loop = false,
        float level = 1f,
        SoundStops stops = SoundStops.None,
        long start = 0)
    {
        if (!(level is >= 0f and <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Must be between 0 and 1.");
        }

        return Begin((id, false), new(outputs, loop, level, stops, likeThis: null, _clock.GetTimestamp(), start));
    }

    /// <summary>
    /// Plays a sound once for the user alone, to try it out. It is apart from what <see cref="Play"/> starts of the
    /// same sound, also while either is being loaded: only stopping the sound ends both.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="likeThis">The sound with another volume, loudness choice or trim, to try them before they are saved.</param>
    /// <returns>What happened.</returns>
    public SoundPlayResult Preview(SoundId id, Sound? likeThis = null) =>
        Begin((id, true), new(AudioOutputs.Me, loop: false, level: 1, SoundStops.None, likeThis, _clock.GetTimestamp(), start: 0));

    /// <summary>
    /// Fades out the previews of a sound, and does not start one that is still being loaded.
    /// </summary>
    /// <param name="id">The sound.</param>
    public void StopPreview(SoundId id)
    {
        lock (_gate)
        {
            Cancel((id, true));
            foreach (var voice in GetVoices(id).Where(voice => IsPreview(voice.Tag)))
            {
                _engine.StopSound(voice.Voice);
            }
        }
    }

    /// <summary>
    /// Gets whether a voice is a preview.
    /// </summary>
    /// <param name="tag">Its <see cref="VoiceInfo.Tag"/>.</param>
    /// <returns>Whether <see cref="Preview"/> started it.</returns>
    public static bool IsPreview(long tag) => tag < 0;

    private SoundPlayResult Begin((SoundId Id, bool IsPreview) key, Request request)
    {
        lock (_gate)
        {
            Cancel(key);
            var id = key.Id;
            if (_cache.TryGet(id, out var clip))
            {
                return Start(key, clip, request);
            }

            var load = _cache.LoadNowAsync(id);
            if (load.IsCompleted)
            {
                return Finish(key, load.Result, request);
            }

            _loading.Add(key, request);
            return new(SoundPlayOutcome.Loading) { Later = StartWhenLoadedAsync(key, load, request) };
        }
    }

    /// <summary>
    /// Fades out every voice of a sound, and does not start it if it is still being loaded.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="fadeOut">The length of the fade, as for <see cref="IAudioEngine.StopSound"/>.</param>
    public void Stop(SoundId id, TimeSpan? fadeOut = null)
    {
        lock (_gate)
        {
            Cancel((id, false));
            Cancel((id, true));
            foreach (var voice in GetVoices(id))
            {
                _engine.StopSound(voice.Voice, fadeOut);
            }
        }
    }

    /// <summary>
    /// Fades out everything but one sound, and starts none of the others that are still being loaded.
    /// </summary>
    /// <param name="id">The sound that goes on.</param>
    public void StopOthers(SoundId id)
    {
        lock (_gate)
        {
            StopAllBut(id, SoundStops.Others, except: default, _clock.GetTimestamp());
        }
    }

    /// <summary>
    /// Fades out everything the engine plays, and starts none of the sounds that are still being loaded.
    /// </summary>
    /// <param name="fadeOut">The length of the fade, as for <see cref="IAudioEngine.StopAllSounds"/>.</param>
    public void StopAll(TimeSpan? fadeOut = null)
    {
        lock (_gate)
        {
            CancelAll();
            _engine.StopAllSounds(fadeOut);
        }
    }

    /// <summary>
    /// Gets the voices of a sound that are playing, paused or fading out.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <returns>The voices; none if it does not play.</returns>
    public IReadOnlyList<VoiceInfo> GetVoices(SoundId id)
    {
        long tag;
        lock (_gate)
        {
            if (!_tags.TryGetValue(id, out tag))
            {
                return [];
            }
        }

        var voices = new VoiceInfo[VoicePool.Capacity];
        return [.. voices.Take(_engine.GetVoices(voices)).Where(voice => Math.Abs(voice.Tag) == tag)];
    }

    /// <summary>
    /// Gets the sound that a voice or an event of the engine belongs to.
    /// </summary>
    /// <param name="tag">Its <see cref="VoiceInfo.Tag"/> or <see cref="EngineEvent.Tag"/>.</param>
    /// <param name="id">The sound. It may have been removed from the library since.</param>
    /// <returns>Whether this player started it.</returns>
    public bool TryGetSound(long tag, out SoundId id)
    {
        lock (_gate)
        {
            var isKnown = tag != 0 && tag >= -_sounds.Count && tag <= _sounds.Count;
            id = isKnown ? _sounds[(int)Math.Abs(tag) - 1] : default;
            return isKnown;
        }
    }

    /// <summary>
    /// Gets the number that was given to <see cref="Play"/> for a voice. It is known as soon as anybody can find the voice.
    /// </summary>
    /// <param name="voice">The voice.</param>
    /// <returns>The number, or 0 if none was given.</returns>
    public long GetStart(VoiceId voice)
    {
        lock (_gate)
        {
            return _starts.GetValueOrDefault(voice);
        }
    }

    /// <summary>
    /// Lets go of the library, and starts none of the sounds that are still being loaded. What plays goes on.
    /// </summary>
    public void Dispose()
    {
        _library.Changed -= OnLibraryChanged;
        lock (_gate)
        {
            CancelAll();
        }
    }

    private async Task<SoundPlayResult> StartWhenLoadedAsync((SoundId Id, bool IsPreview) key, Task<SoundLoadResult> load, Request request)
    {
        // A request that is taken back says so at once, not when its file is read.
        await Task.WhenAny(load, request.Cancelled.Task).ConfigureAwait(false);
        lock (_gate)
        {
            if (_loading.GetValueOrDefault(key) != request)
            {
                return new(SoundPlayOutcome.Cancelled);
            }

            var loaded = load.Result;
            _loading.Remove(key);
            return loaded.Clip is not null && _clock.GetElapsedTime(request.Time) > StartLimit
                ? new(SoundPlayOutcome.LoadedTooLate)
                : Finish(key, loaded, request);
        }
    }

    // From here on, everything is called with the lock held.
    private void Cancel((SoundId Id, bool IsPreview) key)
    {
        if (_loading.Remove(key, out var request))
        {
            request.Cancelled.TrySetResult();
        }
    }

    private void CancelAll()
    {
        foreach (var key in _loading.Keys.ToList())
        {
            Cancel(key);
        }
    }

    private SoundPlayResult Finish((SoundId Id, bool IsPreview) key, SoundLoadResult loaded, Request request) => loaded.Clip is { } clip
        ? Start(key, clip, request)
        : new(SoundPlayOutcome.NotLoaded) { LoadOutcome = loaded.Outcome, Message = loaded.Message };

    private SoundPlayResult Start((SoundId Id, bool IsPreview) key, SoundClip clip, Request request)
    {
        var id = key.Id;

        // Looked at only now: a sound removed after this has its voice stopped by the library's event.
        if (!_library.Snapshot.TryGetSound(id, out var sound))
        {
            return new(SoundPlayOutcome.NotLoaded) { LoadOutcome = SoundLoadOutcome.UnknownSound };
        }

        if (!_tags.TryGetValue(id, out var tag))
        {
            _sounds.Add(id);
            tag = _sounds.Count;
            _tags.Add(id, tag);
        }

        var settings = _settings;
        var like = request.LikeThis ?? sound;
        var gain = PlaybackGain.Linear(
            sound.Analysis, like.VolumeDb, like.Normalize ?? settings.EffectiveNormalize, settings.EffectiveTargetLufs);
        var result = _engine.PlaySound(clip, new PlayOptions
        {
            Gain = gain * request.Level,
            MeSend = request.Outputs.HasFlag(AudioOutputs.Me) ? 1f : 0f,
            OthersSend = request.Outputs.HasFlag(AudioOutputs.Others) ? 1f : 0f,
            Loop = request.Loop,
            Trim = like.Trim,
            Tag = key.IsPreview ? -tag : tag,
        });
        if (result.Refusal == PlayRefusal.None && request.Start != 0)
        {
            ForgetEnded();
            _starts[result.Voice] = request.Start;
        }

        if (result.Refusal == PlayRefusal.None && request.Stops != SoundStops.None)
        {
            StopAllBut(id, request.Stops, except: result.Voice, request.Time);
        }

        return new(result.Refusal == PlayRefusal.None ? SoundPlayOutcome.Started : SoundPlayOutcome.Refused)
        {
            Voice = result.Voice,
            PlayingOn = result.PlayingOn,
            Refusal = result.Refusal,
        };
    }

    private void ForgetEnded()
    {
        if (_starts.Count >= VoicePool.Capacity)
        {
            var voices = new VoiceInfo[VoicePool.Capacity];
            var playing = voices.Take(_engine.GetVoices(voices)).Select(voice => voice.Voice).ToHashSet();
            foreach (var voice in _starts.Keys.Where(voice => !playing.Contains(voice)).ToList())
            {
                _starts.Remove(voice);
            }
        }
    }

    private void StopAllBut(SoundId id, SoundStops stops, VoiceId except, long time)
    {
        // Of the sounds still being loaded, only those asked for before.
        foreach (var (key, _) in _loading.Where(loading => loading.Value.Time <= time && stops.HasFlag(KindOf(loading.Key.Id == id))).ToList())
        {
            Cancel(key);
        }

        var tag = _tags.GetValueOrDefault(id);
        var voices = new VoiceInfo[VoicePool.Capacity];
        foreach (var voice in voices.AsSpan(0, _engine.GetVoices(voices)))
        {
            if (voice.Voice != except && voice.State != VoicePlayState.Ending
                && stops.HasFlag(KindOf(Math.Abs(voice.Tag) == tag)))
            {
                _engine.StopSound(voice.Voice);
            }
        }

        static SoundStops KindOf(bool isSame) => isSame ? SoundStops.Itself : SoundStops.Others;
    }

    private void OnLibraryChanged(object? sender, LibraryChange change)
    {
        if (change.Kind == LibraryChangeKind.SoundsRemoved)
        {
            foreach (var id in change.Sounds)
            {
                Stop(id);
            }
        }
    }

    // Compared by reference: each call of Play is a request of its own.
    private sealed class Request(AudioOutputs outputs, bool loop, float level, SoundStops stops, Sound? likeThis, long time, long start)
    {
        public AudioOutputs Outputs => outputs;

        public bool Loop => loop;

        public float Level => level;

        public SoundStops Stops => stops;

        public Sound? LikeThis => likeThis;

        public long Time => time;

        public long Start => start;

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
