using SoundNation.App.Diagnostics;
using SoundNation.App.Editor;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;
using SoundNation.Core.Settings;
using SoundNation.Core.Storage;

namespace SoundNation.App.Services;

/// <summary>
/// Whether the sound library is there.
/// </summary>
internal enum SessionState
{
    /// <summary>It is being opened.</summary>
    Opening,

    /// <summary>It can be used. It may still be read-only.</summary>
    Ready,

    /// <summary>It could not be opened; see <see cref="SoundSession.Failure"/>.</summary>
    Failed,
}

/// <summary>
/// The sound library while the app runs, with the memory cache, the player and the importer that go with it.
/// The library opens in the background, so the window never waits for it.
/// </summary>
/// <remarks>
/// Use it on the UI thread, and events are raised on it. Only <see cref="CloseAsync"/> runs anywhere, because
/// quitting must not need the UI thread. The library itself can be read from any thread, and its own events
/// come on any; use <see cref="LibraryChanged"/> instead of them.
/// </remarks>
internal sealed class SoundSession : IDisposable
{
    private readonly string _directory;
    private readonly IAudioEngine _engine;
    private readonly SettingsService _settings;
    private readonly SoundCache.DecodeFile _decode;
    private readonly PictureMaker _pictures;
    private readonly Action<string> _log;
    private readonly UiRefresh _libraryRefresh;
    private readonly UiRefresh _stateRefresh;
    private readonly CancellationTokenSource _closing = new();

    // Imports and exports under way. Added to on the UI thread, waited for on the pool.
    private readonly Lock _workGate = new();
    private readonly HashSet<Task> _work = [];

    // The library as soon as it is open, which is before the UI thread hears of it. Quitting waits for this.
    private Task<Parts>? _opening;
    private Parts? _parts;
    private string? _lastBoard;

    /// <param name="directory">The library folder.</param>
    /// <param name="engine">The engine sounds are played on.</param>
    /// <param name="settings">The settings, for the loudness and the memory for sounds.</param>
    /// <param name="decode">Decodes a sound file.</param>
    /// <param name="pictures">Draws the pictures of packs again.</param>
    /// <param name="log">Records an event.</param>
    public SoundSession(string directory, IAudioEngine engine, SettingsService settings, SoundCache.DecodeFile decode, PictureMaker pictures, Action<string> log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(decode);
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(log);

        _directory = directory;
        _engine = engine;
        _settings = settings;
        _decode = decode;
        _pictures = pictures;
        _log = log;
        _libraryRefresh = new(() => LibraryChanged?.Invoke(this, EventArgs.Empty));
        _stateRefresh = new(() => StateChanged?.Invoke(this, EventArgs.Empty));
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>
    /// Raised after <see cref="State"/>, <see cref="EditObstacle"/> or <see cref="IsSaveFailing"/> changed.
    /// </summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Raised after sounds, boards or the state of a sound's file changed, once for many changes. It says only
    /// "look again": read <see cref="Snapshot"/>. Also raised when the library has opened.
    /// </summary>
    public event EventHandler? LibraryChanged;

    /// <summary>Gets whether the library is there.</summary>
    public SessionState State { get; private set; }

    /// <summary>Gets why the library could not be opened, in words for the user.</summary>
    public string? Failure { get; private set; }

    /// <summary>Gets the library, or <see langword="null"/> until it is <see cref="SessionState.Ready"/>.</summary>
    public SoundLibrary? Library => _parts?.Library;

    /// <summary>Gets the player, or <see langword="null"/>. Pages use <see cref="Playback"/> instead.</summary>
    public LibrarySoundPlayer? Player => _parts?.Player;

    /// <summary>Gets the cache, or <see langword="null"/>.</summary>
    public SoundCache? Cache => _parts?.Cache;

    /// <summary>Gets the sounds and boards as they are now. Empty until the library is open.</summary>
    public LibrarySnapshot Snapshot => _parts?.Library.Snapshot ?? LibrarySnapshot.Empty;

    /// <summary>Gets a value indicating whether the library's last save failed. It is tried again until it works.</summary>
    public bool IsSaveFailing => _parts?.Library.SaveStatus == LibrarySaveStatus.Failed;

    /// <summary>
    /// Gets why nothing in the library can be changed now, in words for the user, or <see langword="null"/>
    /// if it can. Everything that edits is disabled with this as its reason.
    /// </summary>
    public string? EditObstacle => State switch
    {
        SessionState.Opening => Texts.Library_Opening,
        SessionState.Failed => Failure,
        _ => _parts!.Library.ReadOnlyReason switch
        {
            LibraryReadOnlyReason.None => null,
            LibraryReadOnlyReason.NewerVersion =>
                Texts.Library_NewerVersion,
            LibraryReadOnlyReason.InUseElsewhere =>
                Texts.Library_InUse,
            LibraryReadOnlyReason.FolderNotWritable =>
                Texts.Library_NotWritable,
            _ => Texts.Library_FileTooLarge,
        },
    };

    /// <summary>
    /// Gets what happened to the library file when it was opened, in words for the user, or
    /// <see langword="null"/> if all was well.
    /// </summary>
    public string? OpenNote
    {
        get
        {
            if (_parts?.Library.OpenReport is not { } report)
            {
                return null;
            }

            var kept = report.KeptAs is null ? "" : $" {Texts.Library_OldFileKept}";
            return report.Outcome switch
            {
                DocumentLoadOutcome.RecoveredFromPreviousCopy =>
                    $"{Texts.Library_Recovered}{kept}",
                DocumentLoadOutcome.Reset => $"{Texts.Library_Reset}{kept}",
                DocumentLoadOutcome.Loaded when report.KeptAs is not null =>
                    Texts.Library_SomeUnreadable,
                _ => null,
            };
        }
    }

    /// <summary>
    /// Opens the library in the background. Also tries again after a failure.
    /// </summary>
    public void Open()
    {
        if (_opening is not null && State != SessionState.Failed)
        {
            return;
        }

        State = SessionState.Opening;
        Failure = null;
        _stateRefresh.Request();
        var sounds = _settings.Current.Sounds;
        _opening = Task.Run(() => OpenPartsAsync(sounds));
        _ = PublishAsync(_opening);
    }

    /// <summary>
    /// Changes the library, if it can be changed now.
    /// </summary>
    /// <param name="edit">Makes one or more changes. Do not write back lists that were read earlier.</param>
    /// <returns>Whether the change was made. If not, <see cref="EditObstacle"/> says why.</returns>
    public bool TryEdit(Action<SoundLibrary> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);

        if (EditObstacle is not null)
        {
            return false;
        }

        edit(_parts!.Library);
        return true;
    }

    /// <summary>
    /// Imports files and folders; see <see cref="SoundImporter.ImportAsync"/>. Quitting cancels it.
    /// </summary>
    /// <param name="paths">The files and folders.</param>
    /// <param name="board">A board to put the sounds on.</param>
    /// <param name="asFavorites">Whether to make the sounds favorites.</param>
    /// <param name="progress">Told about each file. A <see cref="Progress{T}"/> made on the UI thread reports there.</param>
    /// <param name="cancellationToken">Stops the import. What was added stays.</param>
    /// <returns>What became of each file.</returns>
    /// <exception cref="InvalidOperationException">The library cannot be changed now; see <see cref="EditObstacle"/>.</exception>
    /// <exception cref="OperationCanceledException">The import was cancelled before its first file.</exception>
    public Task<SoundImportReport> ImportAsync(
        IEnumerable<string> paths,
        BoardId? board = null,
        bool asFavorites = false,
        IProgress<SoundImportProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(EditObstacle, (parts, either) => parts.Importer.ImportAsync(paths, board, asFavorites, progress, either), cancellationToken);

    /// <summary>
    /// Adds the sounds of a pack on a new board, or nothing; see <see cref="SoundPackImporter.ImportAsync"/>.
    /// Quitting cancels it.
    /// </summary>
    /// <param name="pack">The pack. It must stay open meanwhile.</param>
    /// <param name="progress">Told how many of the files are done.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    /// <returns>The new board.</returns>
    /// <exception cref="InvalidOperationException">The library cannot be changed now; see <see cref="EditObstacle"/>.</exception>
    /// <exception cref="PackException">Something in the pack is wrong.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public async Task<Board> ImportPackAsync(SoundPack pack, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var board = await RunAsync(
            EditObstacle,
            (parts, either) => new SoundPackImporter(parts.Library, parts.Cache).ImportAsync(pack, RedrawAsync, progress, either),
            cancellationToken);
        if (!_closing.IsCancellationRequested)
        {
            // The import kept none of them in memory.
            _ = _parts!.Cache.PreloadAsync(board.Items.Select(item => item.Sound));
        }

        return board;
    }

    /// <summary>
    /// Looks at sounds that are to be exported.
    /// </summary>
    /// <param name="sounds">The sounds, in the order they get in the pack.</param>
    /// <returns>What would be in the pack.</returns>
    /// <exception cref="InvalidOperationException">The library is not open.</exception>
    public Task<PackExport> PrepareExportAsync(IReadOnlyList<SoundId> sounds) =>
        RunAsync(Library is null ? EditObstacle : null, (parts, _) => PackExport.PrepareAsync(parts.Library, sounds), default);

    /// <summary>
    /// Writes a pack; see <see cref="PackExport.WriteAsync"/>. Quitting cancels it.
    /// </summary>
    /// <param name="export">The sounds.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="about">What the user wrote about the pack.</param>
    /// <param name="progress">Told how many sounds are written.</param>
    /// <param name="cancellationToken">Cancels it. Nothing is left behind.</param>
    /// <returns>A task that completes when the file is there.</returns>
    public Task ExportAsync(PackExport export, string path, PackInfo about, IProgress<int>? progress = null, CancellationToken cancellationToken = default) =>
        RunAsync(
            Library is null ? EditObstacle : null,
            async (_, either) =>
            {
                // Not back to the UI thread, which waits for this while the app quits.
                await export.WriteAsync(path, about, progress, either).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>
    /// Stops telling the UI anything. Call it on the UI thread before <see cref="CloseAsync"/>.
    /// </summary>
    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _libraryRefresh.Dispose();
        _stateRefresh.Dispose();
    }

    /// <summary>
    /// Stops all sounds, cancels imports, and saves and closes the library. Never waits for the UI thread.
    /// </summary>
    /// <returns>A task that completes when another copy of the program can open the library.</returns>
    public async Task CloseAsync()
    {
        _parts?.Player.StopAll();
        await _closing.CancelAsync().ConfigureAwait(false);
        if (_opening is null)
        {
            return;
        }

        Parts parts;
        try
        {
            parts = await _opening.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // It never opened, and what was opened on the way is closed again.
            return;
        }

        Task[] work;
        lock (_workGate)
        {
            work = [.. _work];
        }

        await Task.WhenAll(work.Select(task => Task.WhenAny(task))).ConfigureAwait(false);

        // Also takes back sounds that were still being loaded to start.
        parts.Player.StopAll();
        parts.Player.Dispose();
        parts.Cache.Dispose();
        try
        {
            await parts.Library.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log($"The last changes to the library could not be saved: {AppLog.Describe(exception)}.");
        }

        await parts.Library.DisposeAsync().ConfigureAwait(false);
    }

    // What a pack calls a picture is only stored after it was decoded and written again.
    private async Task<byte[]> RedrawAsync(byte[] picture, CancellationToken cancellationToken)
    {
        try
        {
            return await _pictures.MakeAsync(() => Task.FromResult<Stream>(new MemoryStream(picture, writable: false)), cancellationToken).ConfigureAwait(false);
        }
        catch (PictureException exception)
        {
            throw new PackException(PackProblem.Damaged, "A picture cannot be decoded.", exception);
        }
    }

    // Work on the library that closing it cancels and then waits for.
    private async Task<T> RunAsync<T>(string? obstacle, Func<Parts, CancellationToken, Task<T>> start, CancellationToken cancellationToken)
    {
        if (obstacle is not null)
        {
            throw new InvalidOperationException(obstacle);
        }

        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        var work = start(_parts!, either.Token);
        lock (_workGate)
        {
            _work.Add(work);
        }

        try
        {
            return await work;
        }
        finally
        {
            lock (_workGate)
            {
                _work.Remove(work);
            }
        }
    }

    private async Task<Parts> OpenPartsAsync(SoundSettings sounds)
    {
        var library = await SoundLibrary.OpenAsync(_directory, log: _log, cancellationToken: _closing.Token).ConfigureAwait(false);
        var cache = new SoundCache(library, sounds.EffectiveMemoryBudgetBytes, _log, _decode);
        return new(library, cache, new(library, cache, _engine, sounds), new(library, cache));
    }

    private async Task PublishAsync(Task<Parts> opening)
    {
        try
        {
            // Back on the UI thread. If that is gone, nobody needs to know.
            _parts = await opening;
        }
        catch (Exception exception)
        {
            _log($"The library could not be opened: {AppLog.Describe(exception)}.");
            State = SessionState.Failed;
            Failure = exception is IOException or UnauthorizedAccessException
                ? Texts.Library_OpenDenied
                : Texts.Library_OpenFailed;
            _stateRefresh.Request();
            return;
        }

        State = SessionState.Ready;
        var library = _parts.Library;
        library.Changed += (_, _) => _libraryRefresh.Request();
        library.MediaStateChanged += (_, _) => _libraryRefresh.Request();
        library.SaveStatusChanged += (_, _) => _stateRefresh.Request();
        ApplySettings();
        Preload();
        _stateRefresh.Request();
        _libraryRefresh.Request();
    }

    // What the user will probably play first, then the rest while there is room.
    private void Preload()
    {
        _lastBoard = _settings.Current.Window.LastBoard;
        _ = _parts!.Cache.PreloadAsync(FindOpenSounds().Concat(Snapshot.Sounds.Select(sound => sound.Id)).Distinct());
    }

    private IEnumerable<SoundId> FindOpenSounds() => _lastBoard == WindowSettings.Favorites
        ? Snapshot.Sounds.Where(sound => sound.IsFavorite == true).Select(sound => sound.Id)
        : Snapshot.Boards.Where(board => board.Id.ToString() == _lastBoard).SelectMany(board => board.Items).Select(item => item.Sound);

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_parts is null)
        {
            return;
        }

        if (ApplySettings())
        {
            Preload();
        }

        if (_settings.Current.Window.LastBoard is var last && last != _lastBoard)
        {
            // The user or a profile opened another board. The rest may still wait for its turn.
            _lastBoard = last;
            _ = _parts.Cache.PreloadAsync(FindOpenSounds(), isNext: true);
        }
    }

    // Returns whether there is more room than before.
    private bool ApplySettings()
    {
        var sounds = _settings.Current.Sounds;
        _parts!.Player.Settings = sounds;
        var before = _parts.Cache.MemoryBudgetBytes;
        if (before != sounds.EffectiveMemoryBudgetBytes)
        {
            _parts.Cache.MemoryBudgetBytes = sounds.EffectiveMemoryBudgetBytes;
        }

        return before < sounds.EffectiveMemoryBudgetBytes;
    }

    private sealed record Parts(SoundLibrary Library, SoundCache Cache, LibrarySoundPlayer Player, SoundImporter Importer);
}
