using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using SoundNation.Audio.Import;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;

namespace SoundNation.Audio.Library;

/// <summary>
/// The library's sounds in memory, decoded and ready to play. Files are decoded in the background, and
/// the sounds not played for longest make room when the memory budget is used up.
/// </summary>
/// <remarks>
/// <para>All members can be called from any thread and none waits for a file. Sounds that share a file
/// share its samples. Dropping a sound from the cache does not disturb a voice that is playing it; its
/// memory is free once the voice has ended.</para>
/// <para>The cache follows the library: added and relinked sounds are loaded if there is room, and
/// removed ones are dropped. What decoding finds out about a file goes back into the library: its
/// state, and its measurements when they were missing or out of date.</para>
/// <para>A file that takes longer than <see cref="TimeLimit"/> is reported as failed. If a decoder in another
/// process hangs, cancelling ends that process, and the thread is free again a moment later. A disk or a network
/// folder can also hang, and nothing stops a thread that waits for one. So the thread is left behind while
/// another takes over. After <see cref="MaxStuckThreads"/> of those the hung threads are no longer replaced, and
/// once none is left to work, loading fails at once instead of waiting forever. All are background
/// threads, so they never keep the program from closing.</para>
/// </remarks>
public sealed class SoundCache : IDisposable
{
    /// <summary>How many files are decoded at once.</summary>
    internal const int MaxThreads = 2;

    /// <summary>How many hung threads are replaced.</summary>
    internal const int MaxStuckThreads = 4;

    /// <summary>
    /// How long decoding one file may take. The longest sound, 20 minutes, takes seconds; the rest is for a
    /// slow PC on which a game leaves these threads little time.
    /// </summary>
    internal static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(2);

    private const int BytesPerFrame = AudioEngineFormat.ChannelCount * sizeof(float);
    private const int HashBufferBytes = 128 * 1024;

    private readonly SoundLibrary _library;
    private readonly DecodeFile _decode;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;

    // Read without the lock, so that playing a sound never waits. Changed only with it.
    private readonly ConcurrentDictionary<string, LoadedClip> _loaded = new(StringComparer.Ordinal);
    private long _uses;

    // Guards everything below it, and is never held while the library or a decoder is called.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Load> _loads = new(StringComparer.Ordinal);
    private readonly PriorityQueue<Load, (LoadPriority Priority, long Number)> _queue = new();
    private readonly List<Load> _stuck = [];
    private long _budgetBytes;
    private long _loadedBytes;
    private long _reservedBytes;
    private long _requests;
    private int _threads;
    private TimeSpan _decodeTime;
    private bool _disposed;

    /// <summary>
    /// Creates an empty cache. Dispose it before the library.
    /// </summary>
    /// <param name="library">The library whose sounds to load.</param>
    /// <param name="memoryBudgetBytes">How much memory the samples may take, normally
    /// <see cref="Core.Settings.SoundSettings.EffectiveMemoryBudgetBytes"/>.</param>
    /// <param name="log">Called with a line for each notable event. The lines hold no paths and no sound names.</param>
    /// <param name="decode">Decodes a file. By default this process does it, which is not safe for files from strangers:
    /// <see cref="Import.Workers.WorkerSoundDecoder"/> is.</param>
    public SoundCache(SoundLibrary library, long memoryBudgetBytes, Action<string>? log = null, DecodeFile? decode = null)
        : this(library, memoryBudgetBytes, log, decode ?? new SoundFileDecoder().Decode, TimeProvider.System)
    {
    }

    internal SoundCache(SoundLibrary library, long memoryBudgetBytes, Action<string>? log, DecodeFile decode, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentOutOfRangeException.ThrowIfNegative(memoryBudgetBytes);

        _library = library;
        _budgetBytes = memoryBudgetBytes;
        _log = log ?? (_ => { });
        _decode = decode;
        _clock = clock;
        library.Changed += OnLibraryChanged;
        library.MediaStateChanged += OnMediaStateChanged;
    }

    /// <summary>Decodes a file, as <see cref="SoundFileDecoder.Decode"/> does.</summary>
    /// <param name="file">The file, a <see cref="FileStream"/>.</param>
    /// <param name="fileName">The file's name.</param>
    /// <param name="options">How to decode.</param>
    /// <param name="cancellationToken">Stops the decoding.</param>
    /// <returns>The decoded sound.</returns>
    public delegate DecodedSound DecodeFile(Stream file, string? fileName, SoundDecodeOptions? options, CancellationToken cancellationToken);

    // In the order they are served.
    private enum LoadPriority
    {
        PlayNow,
        Import,
        PreloadNext,
        Preload,
    }

    /// <summary>
    /// Gets or sets how much memory the samples may take. Lowering it drops sounds at once.
    /// </summary>
    /// <remarks>
    /// Files being decoded count with what they are expected to need. A sound that is played is loaded
    /// even when it alone is larger than the budget.
    /// </remarks>
    public long MemoryBudgetBytes
    {
        get
        {
            lock (_gate)
            {
                return _budgetBytes;
            }
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            lock (_gate)
            {
                _budgetBytes = value;
                MakeRoom(0);
            }
        }
    }

    /// <summary>
    /// Gets a sound if it is in memory. Never waits.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="clip">Its samples.</param>
    /// <returns>Whether it is in memory. If not, <see cref="LoadNowAsync"/> loads it.</returns>
    public bool TryGet(SoundId id, [NotNullWhen(true)] out SoundClip? clip)
    {
        clip = _library.Snapshot.TryGetSound(id, out var sound) && sound.Media is { } media ? Find(media.Sha256) : null;
        return clip is not null;
    }

    /// <summary>
    /// Loads a sound before all others, because the user wants to play it. If the memory budget is used
    /// up, the sounds not played for longest are dropped.
    /// </summary>
    /// <param name="id">The sound. A missing or damaged one is tried again.</param>
    /// <param name="cancellationToken">Stops waiting. The sound is still loaded.</param>
    /// <returns>The sound, or why it could not be loaded.</returns>
    public Task<SoundLoadResult> LoadNowAsync(SoundId id, CancellationToken cancellationToken = default)
    {
        if (!_library.Snapshot.TryGetSound(id, out var sound))
        {
            return Task.FromResult(new SoundLoadResult(SoundLoadOutcome.UnknownSound));
        }

        if (sound.Media is not { } media)
        {
            return Task.FromResult(new SoundLoadResult(SoundLoadOutcome.Missing));
        }

        lock (_gate)
        {
            return Find(media.Sha256) is { } clip
                ? Task.FromResult(new SoundLoadResult(SoundLoadOutcome.Loaded) { Clip = clip })
                : Request(media, LoadPriority.PlayNow).Completion.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Loads sounds in the background while there is room in the memory budget. It never drops one sound
    /// to load another.
    /// </summary>
    /// <param name="ids">The sounds, the most important first.</param>
    /// <param name="isNext">Whether to load them before those that wait to be loaded in the background already.</param>
    /// <returns>A task with one result per sound, in the same order. There is no need to wait for it.
    /// The results hold the samples, so do not keep them.</returns>
    public Task<SoundLoadResult[]> PreloadAsync(IEnumerable<SoundId> ids, bool isNext = false)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return Task.WhenAll(ids.Select(id => Preload(id, isNext ? LoadPriority.PreloadNext : LoadPriority.Preload)).ToList());
    }

    /// <summary>
    /// Gets what the cache holds and does now.
    /// </summary>
    /// <returns>The numbers.</returns>
    public SoundCacheStatistics GetStatistics()
    {
        lock (_gate)
        {
            return new(_loaded.Count, _loadedBytes, _loads.Count, _stuck.Count, _decodeTime);
        }
    }

    /// <summary>
    /// Drops every sound and stops loading. It does not wait for the decoding threads: they end on their
    /// own, and one that waits for a hung disk ends with the program.
    /// </summary>
    public void Dispose()
    {
        _library.Changed -= OnLibraryChanged;
        _library.MediaStateChanged -= OnMediaStateChanged;
        lock (_gate)
        {
            _disposed = true;
            foreach (var load in _loads.Values.ToList())
            {
                load.Cancellation?.Cancel();
                Finish(load, new(SoundLoadOutcome.Cancelled));
            }

            _queue.Clear();
            _loaded.Clear();
            _loadedBytes = 0;
        }
    }

    /// <summary>
    /// Decodes a file that was just stored and is not in the library yet, and keeps its samples if there
    /// is room. Call <see cref="DropIfUnused"/> if the file does not become a sound.
    /// </summary>
    /// <param name="media">The file.</param>
    /// <param name="cancellationToken">Stops decoding.</param>
    internal async Task<SoundLoadResult> LoadImportedAsync(SoundMedia media, CancellationToken cancellationToken)
    {
        Load load;
        lock (_gate)
        {
            load = Request(media, LoadPriority.Import);
            load.Importers++;
        }

        try
        {
            return await load.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                load.Importers--;
                if (load is { Importers: 0, IsWantedByLibrary: false })
                {
                    load.Cancellation?.Cancel();
                    Finish(load, new(SoundLoadOutcome.Cancelled));
                }
            }
        }
    }

    /// <summary>
    /// Drops a file's samples unless a sound uses the file.
    /// </summary>
    internal void DropIfUnused(string sha256)
    {
        lock (_gate)
        {
            if (!IsUsed(sha256))
            {
                Drop(sha256);
            }
        }
    }

    private static SoundLoadResult TimedOut() => new(SoundLoadOutcome.TimedOut) { Message = Texts.File_TimedOut };

    // How much memory a file needs. When it was never decoded this is a guess: 128 kbit/s for the
    // lossy formats and six times that for the others. The true size replaces it after decoding.
    private static long EstimateBytes(SoundMedia media, long? frames)
    {
        var maxBytes = AudioEngineFormat.ToFrames(new SoundDecodeOptions().MaxDuration) * (long)BytesPerFrame;
        var growth = media.Extension is ".wav" or ".flac" ? 4 : 24;
        return frames is { } known
            ? Math.Clamp(known, 0, maxBytes / BytesPerFrame) * BytesPerFrame
            : Math.Min(media.ByteLength, maxBytes / growth) * growth;
    }

    private SoundClip? Find(string sha256)
    {
        if (!_loaded.TryGetValue(sha256, out var loaded))
        {
            return null;
        }

        Volatile.Write(ref loaded.LastUse, Interlocked.Increment(ref _uses));
        return loaded.Clip;
    }

    private bool IsUsed(string sha256) => _library.Snapshot.SoundsWithContent(sha256).Any();

    private Task<SoundLoadResult> Preload(SoundId id, LoadPriority priority)
    {
        var outcome = _library.GetMediaState(id) switch
        {
            MediaState.Available => SoundLoadOutcome.Loaded,
            MediaState.Missing => SoundLoadOutcome.Missing,
            MediaState.Damaged => SoundLoadOutcome.Damaged,
            MediaState.Unsupported => SoundLoadOutcome.Unsupported,
            _ => SoundLoadOutcome.UnknownSound,
        };
        if (outcome != SoundLoadOutcome.Loaded || !_library.Snapshot.TryGetSound(id, out var sound) || sound.Media is not { } media)
        {
            return Task.FromResult(new SoundLoadResult(outcome == SoundLoadOutcome.Loaded ? SoundLoadOutcome.UnknownSound : outcome));
        }

        lock (_gate)
        {
            // Not counted as a use: only playing a sound is one.
            return _loaded.TryGetValue(media.Sha256, out var loaded)
                ? Task.FromResult(new SoundLoadResult(SoundLoadOutcome.Loaded) { Clip = loaded.Clip })
                : Request(media, priority).Completion.Task;
        }
    }

    private void OnLibraryChanged(object? sender, LibraryChange change)
    {
        if (change.Kind is LibraryChangeKind.SoundsRemoved or LibraryChangeKind.MediaReplaced)
        {
            var used = _library.Snapshot.Sounds.Select(sound => sound.Media?.Sha256).ToHashSet(StringComparer.Ordinal);
            foreach (var sha256 in _loaded.Keys.Where(sha256 => !used.Contains(sha256)))
            {
                DropIfUnused(sha256);
            }
        }

        if (change.Kind is LibraryChangeKind.SoundsAdded or LibraryChangeKind.MediaReplaced)
        {
            _ = PreloadAsync(change.Sounds);
        }
    }

    private void OnMediaStateChanged(object? sender, MediaStateChange change)
    {
        if (change.State == MediaState.Available)
        {
            _ = PreloadAsync(change.Sounds);
        }
    }

    // From here to the threads, everything is called with the lock held.
    private Load Request(SoundMedia media, LoadPriority priority)
    {
        if (!_loads.TryGetValue(media.Sha256, out var load))
        {
            load = new(media, _requests++, priority);
            if (_disposed)
            {
                load.Completion.SetResult(new(SoundLoadOutcome.Cancelled));
                return load;
            }

            // A file that hangs one thread would only hang another one.
            if (MaxThreadsNow() == 0 || _stuck.Any(stuck => stuck.Media.Sha256 == media.Sha256))
            {
                load.Completion.SetResult(TimedOut());
                return load;
            }

            _loads.Add(media.Sha256, load);
            _queue.Enqueue(load, (priority, load.Number));
        }
        else if (priority < load.Priority)
        {
            load.Priority = priority;
            if (!load.IsStarted)
            {
                // Its earlier place in the queue is skipped when its turn comes.
                _queue.Enqueue(load, (priority, load.Number));
            }
        }

        load.IsWantedByLibrary |= priority != LoadPriority.Import;
        StartThread();
        return load;
    }

    private int MaxThreadsNow() => Math.Clamp(MaxThreads + MaxStuckThreads - _stuck.Count, 0, MaxThreads);

    private void StartThread()
    {
        if (_queue.Count > 0 && _threads < MaxThreadsNow())
        {
            _threads++;
            new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "SoundNation decoder" }.Start();
        }
    }

    // Reports the result once. The thread may still be at work on it.
    private void Finish(Load load, SoundLoadResult result)
    {
        if (load.Completion.TrySetResult(result))
        {
            _reservedBytes -= load.ReservedBytes;
            load.ReservedBytes = 0;
            _loads.Remove(load.Media.Sha256);
        }
    }

    private bool HasRoomFor(long bytes) => _loadedBytes + _reservedBytes + bytes <= _budgetBytes;

    private void MakeRoom(long bytes)
    {
        if (HasRoomFor(bytes))
        {
            return;
        }

        foreach (var (sha256, _) in _loaded.OrderBy(loaded => Volatile.Read(ref loaded.Value.LastUse)))
        {
            Drop(sha256);
            if (HasRoomFor(bytes))
            {
                return;
            }
        }
    }

    private void Drop(string sha256)
    {
        if (_loaded.TryRemove(sha256, out var dropped))
        {
            _loadedBytes -= dropped.Bytes;
        }
    }

    // Puts a decoded clip in place of its reservation.
    private bool Keep(Load load, SoundClip clip)
    {
        _reservedBytes -= load.ReservedBytes;
        load.ReservedBytes = 0;

        var bytes = (long)clip.Samples.Length * sizeof(float);
        if (load.Priority == LoadPriority.PlayNow)
        {
            MakeRoom(bytes);
        }
        else if (!HasRoomFor(bytes))
        {
            return false;
        }

        // Of the sounds never played, those loaded last were the least important, so they go first.
        var lastUse = load.Priority == LoadPriority.PlayNow ? Interlocked.Increment(ref _uses) : -load.Number;
        if (_loaded.TryAdd(load.Media.Sha256, new(clip, bytes, lastUse)))
        {
            _loadedBytes += bytes;
        }

        // The sound can have been removed in the meantime. Looked at only now, so that either this or
        // the library's event sees the clip.
        if (load.Importers == 0 && !IsUsed(load.Media.Sha256))
        {
            Drop(load.Media.Sha256);
        }

        return true;
    }

    // The threads. They end when there is nothing to do; starting one takes far less than any decoding.
    private void Work()
    {
        while (TakeNext() is var (load, options, cancellation))
        {
            using (cancellation)
            {
                if (!Run(load, options, cancellation.Token))
                {
                    return;
                }
            }
        }
    }

    private (Load Load, SoundDecodeOptions Options, CancellationTokenSource Cancellation)? TakeNext()
    {
        lock (_gate)
        {
            while (_queue.TryDequeue(out var load, out _))
            {
                if (load.IsStarted || load.Completion.Task.IsCompleted)
                {
                    continue;
                }

                var sounds = _library.Snapshot.SoundsWithContent(load.Media.Sha256).ToList();
                if (sounds.Count == 0 && load.Importers == 0)
                {
                    Finish(load, new(SoundLoadOutcome.Cancelled));
                    continue;
                }

                var frames = sounds.Find(sound => sound.Analysis?.IsCurrent == true)?.Analysis!.FrameCount;
                var bytes = EstimateBytes(load.Media, frames);
                if (load.Priority == LoadPriority.PlayNow)
                {
                    MakeRoom(bytes);
                }
                else if (load.Priority >= LoadPriority.PreloadNext && !HasRoomFor(bytes))
                {
                    Finish(load, new(SoundLoadOutcome.NoRoom));
                    continue;
                }

                load.ReservedBytes = bytes;
                _reservedBytes += bytes;
                load.IsStarted = true;
                load.Cancellation = new();
                var isMeasured = sounds.Count > 0 && sounds.TrueForAll(sound => sound.Analysis?.IsCurrent == true);
                return (load, new() { ExpectedFrames = frames, Measure = !isMeasured }, load.Cancellation);
            }

            _threads--;
            return null;
        }
    }

    // Returns false when the thread was given up in the meantime and has to end.
    private bool Run(Load load, SoundDecodeOptions options, CancellationToken cancellationToken)
    {
        SoundLoadResult result;
        MediaState? state;
        using (var limit = _clock.CreateTimer(_ => GiveUp(load), null, TimeLimit, Timeout.InfiniteTimeSpan))
        {
            (result, state) = Decode(load.Media, options, limit, cancellationToken);
        }

        lock (_gate)
        {
            load.HasEnded = true;
            load.Cancellation = null;
            if (_stuck.Remove(load))
            {
                StartThread();
                return false;
            }

            if (load.Completion.Task.IsCompleted)
            {
                return true;
            }

            if (result.Clip is { } clip && !Keep(load, clip) && load.Priority >= LoadPriority.PreloadNext)
            {
                // Longer than estimated.
                result = new(SoundLoadOutcome.NoRoom) { Analysis = result.Analysis };
            }
        }

        TellLibrary(load.Media, state, result.Analysis);
        lock (_gate)
        {
            Finish(load, result);
        }

        return true;
    }

    private (SoundLoadResult Result, MediaState? State) Decode(SoundMedia media, SoundDecodeOptions options, ITimer limit, CancellationToken cancellationToken)
    {
        try
        {
            using var file = _library.Media.OpenRead(media);
            if (!HasRightContent(file, media, limit, cancellationToken))
            {
                return (new(SoundLoadOutcome.Damaged) { Message = Texts.File_ContentChanged }, MediaState.Damaged);
            }

            // The time for reading a slow disk does not count against the decoder.
            limit.Change(TimeLimit, Timeout.InfiniteTimeSpan);
            file.Position = 0;
            var start = _clock.GetTimestamp();
            var sound = _decode(file, media.FileName, options, cancellationToken);
            var elapsed = _clock.GetElapsedTime(start);
            lock (_gate)
            {
                _decodeTime += elapsed;
            }

            return (
                new(SoundLoadOutcome.Loaded) { Clip = sound.Clip, Analysis = sound.Analysis, Warnings = sound.Warnings },
                MediaState.Available);
        }
        catch (OperationCanceledException)
        {
            return (new(SoundLoadOutcome.Cancelled), null);
        }
        catch (SoundDecodeException exception)
        {
            var (outcome, state) = exception.Failure switch
            {
                SoundDecodeFailure.TooLong => (SoundLoadOutcome.TooLong, MediaState.Unsupported),
                SoundDecodeFailure.Damaged or SoundDecodeFailure.NoAudio => (SoundLoadOutcome.Damaged, MediaState.Damaged),
                _ => (SoundLoadOutcome.Unsupported, MediaState.Unsupported),
            };
            return (new(outcome) { Message = exception.Message }, state);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return (new(SoundLoadOutcome.Missing) { Message = Texts.File_Missing }, MediaState.Missing);
        }
        catch (Exception exception)
        {
            // Also anything unexpected, such as too little memory: on this thread it would end the program.
            _log($"A sound file could not be loaded: {exception.GetType().Name} 0x{exception.HResult:X8}.");
            return (new(SoundLoadOutcome.FileError) { Message = DecodeMessages.FileError(exception) }, null);
        }
    }

    private static bool HasRightContent(Stream file, SoundMedia media, ITimer limit, CancellationToken cancellationToken)
    {
        if (file.Length != media.ByteLength)
        {
            return false;
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[HashBufferBytes];
        int read;
        while ((read = file.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            limit.Change(TimeLimit, Timeout.InfiniteTimeSpan);
            hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset()) == media.Sha256;
    }

    // The time is up. Cancelling ends the decoder, and if it was that which hung, the thread is back in a moment. But
    // nobody waits for it any longer.
    private void GiveUp(Load load)
    {
        lock (_gate)
        {
            if (load.HasEnded || _disposed)
            {
                return;
            }

            _stuck.Add(load);
            _threads--;
            load.Cancellation?.Cancel();
        }

        _log("Decoding a sound file took too long and was given up.");
        TellLibrary(load.Media, MediaState.Damaged, analysis: null);
        lock (_gate)
        {
            Finish(load, TimedOut());
            StartThread();
            if (MaxThreadsNow() == 0)
            {
                foreach (var waiting in _loads.Values.Where(waiting => !waiting.IsStarted).ToList())
                {
                    Finish(waiting, TimedOut());
                }
            }
        }
    }

    // Raises the library's events, so never called with the lock held.
    private void TellLibrary(SoundMedia media, MediaState? state, SoundAnalysis? analysis)
    {
        // An imported file is no sound yet; the importer decides what becomes of it.
        if (!IsUsed(media.Sha256))
        {
            return;
        }

        try
        {
            if (analysis is not null && _library.ReadOnlyReason == LibraryReadOnlyReason.None)
            {
                _library.UpdateAnalysis(media.Sha256, analysis);
            }

            if (state is { } known)
            {
                _library.SetMediaState(media, known);
            }
        }
        catch (Exception exception)
        {
            // The library was closed first, or a listener failed. Neither may end the program from here.
            _log($"The result of loading a sound was not recorded: {exception.GetType().Name}.");
        }
    }

    private sealed class LoadedClip(SoundClip clip, long bytes, long lastUse)
    {
        // The higher, the later. Below zero, the sound was never played.
        public long LastUse = lastUse;

        public SoundClip Clip => clip;

        public long Bytes => bytes;
    }

    // One file on its way into memory, however many callers wait for it.
    private sealed class Load(SoundMedia media, long number, LoadPriority priority)
    {
        public SoundMedia Media => media;

        public long Number => number;

        public LoadPriority Priority { get; set; } = priority;

        public TaskCompletionSource<SoundLoadResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsWantedByLibrary { get; set; }

        public int Importers { get; set; }

        /// <summary>Whether a thread took the file.</summary>
        public bool IsStarted { get; set; }

        /// <summary>Whether that thread is done with the file.</summary>
        public bool HasEnded { get; set; }

        public long ReservedBytes { get; set; }

        /// <summary>Set while a thread works on the file; that thread disposes it.</summary>
        public CancellationTokenSource? Cancellation { get; set; }
    }
}
