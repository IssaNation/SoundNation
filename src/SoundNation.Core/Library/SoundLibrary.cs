using System.Collections.Immutable;
using System.IO.Enumeration;
using System.Runtime.ExceptionServices;
using SoundNation.Core.Backups;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Library;

/// <summary>
/// The user's sounds and boards. It keeps them in memory, saves changes to <c>library.json</c> a moment
/// after they are made, and owns the folders with the sounds' files (<see cref="Media"/>) and their
/// pictures (<see cref="Images"/>).
/// </summary>
/// <remarks>
/// <para>All members can be called from any thread. <see cref="Snapshot"/> is read without waiting.
/// Events are raised on the thread that made the change, after it is visible in the snapshot and
/// without holding a lock. Two threads' events can arrive in either order, so a handler should read the
/// snapshot rather than rebuild it from events.</para>
/// <para>While a library is open, no other copy of the program can change it; a second one opens it
/// read-only. Methods that change a read-only library throw <see cref="LibraryReadOnlyException"/>.</para>
/// <para>Removing a sound never deletes its file or picture at once. The next open deletes files that neither the
/// library nor the copy of its previous save nor a backup uses, and only when nothing about the load was unusual, so
/// a damaged library file can never cost the user their sounds.</para>
/// </remarks>
public sealed class SoundLibrary : IAsyncDisposable
{
    /// <summary>The name of the library file in the library folder.</summary>
    public const string DocumentFileName = "library.json";

    private const string LockFileName = "library.lock";
    private const string MediaFolderName = "Media";
    private const string ImageFolderName = "Images";
    private const int MaxFolderDepth = 16;

    /// <summary>The names of the folders with the sounds' files and pictures, in the library folder.</summary>
    internal static readonly string[] ContentFolderNames = [MediaFolderName, ImageFolderName];

    // Changes in quick succession, such as a dragged volume, are saved together, but not later than this.
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan MaxSaveDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    private readonly JsonDocumentStore<LibraryDocument> _store;
    private readonly FileStream? _lock;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;
    private readonly ITimer _saveTimer;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly ContentFolder[] _folders;

    // Guards everything below it.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, MediaState> _mediaStates = new(StringComparer.Ordinal);
    private volatile LibrarySnapshot _snapshot;
    private long _version;
    private long _savedVersion;
    private long? _unsavedSince;
    private int _failedSaves;
    private LibrarySaveStatus _saveStatus;
    private bool _disposed;
    private bool _closed;

    private SoundLibrary(
        string directory,
        JsonDocumentStore<LibraryDocument> store,
        FileStream? lockFile,
        TimeProvider clock,
        Action<string> log,
        LibraryDocument document,
        LibraryReadOnlyReason readOnlyReason)
    {
        _store = store;
        _lock = lockFile;
        _clock = clock;
        _log = log;
        _snapshot = new(document);
        ReadOnlyReason = readOnlyReason;
        _folders =
        [
            new(Path.Combine(directory, MediaFolderName), readOnlyReason, log),
            new(Path.Combine(directory, ImageFolderName), readOnlyReason, log),
        ];
        Media = new(_folders[0], OnMediaStored);
        Images = new(_folders[1], image => _snapshot.Uses(image));
        _saveTimer = clock.CreateTimer(_ => _ = SaveInBackgroundAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Raised after sounds or boards changed.
    /// </summary>
    public event EventHandler<LibraryChange>? Changed;

    /// <summary>
    /// Raised after sounds became playable or stopped being so.
    /// </summary>
    public event EventHandler<MediaStateChange>? MediaStateChanged;

    /// <summary>
    /// Raised after <see cref="SaveStatus"/> changed, on any thread.
    /// </summary>
    public event EventHandler? SaveStatusChanged;

    /// <summary>
    /// Gets what happened when the library was opened.
    /// </summary>
    public LibraryOpenReport OpenReport { get; private set; } = null!;

    /// <summary>
    /// Gets why the library cannot be changed, or <see cref="LibraryReadOnlyReason.None"/> if it can.
    /// </summary>
    public LibraryReadOnlyReason ReadOnlyReason { get; }

    /// <summary>
    /// Gets the sounds and boards as they are now.
    /// </summary>
    public LibrarySnapshot Snapshot => _snapshot;

    /// <summary>
    /// Gets the folder with the sounds' files.
    /// </summary>
    public MediaStore Media { get; }

    /// <summary>
    /// Gets the folder with the sounds' pictures.
    /// </summary>
    public ImageStore Images { get; }

    /// <summary>
    /// Gets whether every change is on disk.
    /// </summary>
    public LibrarySaveStatus SaveStatus
    {
        get
        {
            lock (_gate)
            {
                return _saveStatus;
            }
        }
    }

    /// <summary>
    /// Gets or sets how large the library file may become when many sounds are added at once.
    /// </summary>
    internal long MaxDocumentBytes { get; set; } = LibraryJson.MaxFileBytes;

    /// <summary>
    /// Opens a library, creating it if there is none. Dispose it to save the last changes and to let
    /// another copy of the program open it.
    /// </summary>
    /// <param name="directory">The library folder.</param>
    /// <param name="clock">The clock for save delays and dates; the system's if not given.</param>
    /// <param name="log">Called with a line for each notable event. The lines hold no paths and no sound names.</param>
    /// <param name="cancellationToken">Cancels opening.</param>
    /// <returns>The library. It is read-only when it cannot be changed safely; see <see cref="ReadOnlyReason"/>.</returns>
    /// <exception cref="IOException">The library file exists but cannot be opened, for example because
    /// another program holds it. Nothing was changed.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the library file was denied.</exception>
    public static Task<SoundLibrary> OpenAsync(
        string directory,
        TimeProvider? clock = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        // Looking at every media file can take a moment, so not on the caller's thread.
        return Task.Run(
            () => OpenCoreAsync(Path.GetFullPath(directory), clock ?? TimeProvider.System, log ?? (_ => { }), cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Adds a sound.
    /// </summary>
    /// <param name="stored">The sound's file, just stored in <see cref="Media"/> and not disposed yet.</param>
    /// <param name="analysis">What was measured when decoding it, if it was. If not, the measurements of a
    /// sound with the same content are taken over.</param>
    /// <param name="name">The name; the file's name if not given.</param>
    /// <param name="board">A board to put the sound at the end of. Ignored if there is no such board.</param>
    /// <param name="isFavorite">Whether it is one of the user's favorites.</param>
    /// <returns>The sound.</returns>
    public Sound AddSound(StoredMedia stored, SoundAnalysis? analysis = null, string? name = null, BoardId? board = null, bool isFavorite = false)
    {
        ArgumentNullException.ThrowIfNull(stored);

        var sound = new Sound
        {
            Id = SoundId.New(),
            Name = LibraryNames.ForSound(name, stored.Media),
            Media = stored.Media,
            AddedUtc = _clock.GetUtcNow(),
            IsFavorite = isFavorite ? true : null,
        };
        Edit(snapshot =>
        {
            stored.Keep();
            sound = sound with { Analysis = LibraryRepair.Repair(analysis) ?? KnownAnalysis(snapshot, stored.Media) };
            var document = snapshot.Document with { Sounds = snapshot.Sounds.Add(sound) };
            var boardIndex = IndexOf(snapshot, board);
            if (boardIndex < 0)
            {
                return (document, new(LibraryChangeKind.SoundsAdded, [sound.Id], []));
            }

            var target = snapshot.Boards[boardIndex];
            target = target with { Items = target.Items.Add(new() { Sound = sound.Id }) };
            return (document with { Boards = snapshot.Boards.SetItem(boardIndex, target) }, new(LibraryChangeKind.SoundsAdded, [sound.Id], [target.Id]));
        });
        SetMediaState(stored.Media, MediaState.Available);
        return sound;
    }

    /// <summary>
    /// Adds a board with new sounds, all in one change.
    /// </summary>
    /// <param name="name">The name of the board; "Board" and a number if empty.</param>
    /// <param name="sounds">The sounds, cleaned like <see cref="LibraryRepair"/> does. They get a new ID and the present
    /// time.</param>
    /// <param name="media">The files of the sounds, just stored and not disposed yet.</param>
    /// <param name="images">The pictures of the sounds, just stored and not disposed yet.</param>
    /// <returns>The board, or <see langword="null"/> if the library file would become too large to be read again.
    /// Nothing was changed then.</returns>
    internal Board? AddBoardWithSounds(string? name, IEnumerable<Sound> sounds, IReadOnlyList<StoredMedia> media, IReadOnlyList<StoredImage> images)
    {
        var addedUtc = _clock.GetUtcNow();
        ImmutableArray<Sound> added = [.. sounds.Select(sound => sound with { Id = SoundId.New(), AddedUtc = addedUtc })];
        Board? board = null;
        Edit(snapshot =>
        {
            var candidate = new Board
            {
                Id = BoardId.New(),
                Name = LibraryNames.ForBoard(name, snapshot.Boards.Length),
                Items = [.. added.Select(sound => new BoardItem { Sound = sound.Id })],
            };
            var document = snapshot.Document with { Sounds = snapshot.Sounds.AddRange(added), Boards = snapshot.Boards.Add(candidate) };
            if (LibraryJson.Measure(document) > MaxDocumentBytes)
            {
                return null;
            }

            foreach (var file in media)
            {
                file.Keep();
            }

            foreach (var image in images)
            {
                Images.TryKeep(image.Image);
            }

            board = candidate;
            return (document, new(LibraryChangeKind.SoundsAdded, [.. added.Select(sound => sound.Id)], [candidate.Id]));
        });
        return board;
    }

    /// <summary>
    /// Gives a sound another file. Its ID, name, volume and boards stay.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="stored">The new file, just stored in <see cref="Media"/> and not disposed yet.</param>
    /// <param name="analysis">What was measured when decoding it, if it was. If not, the measurements of a
    /// sound with the same content are taken over.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool ReplaceMedia(SoundId id, StoredMedia stored, SoundAnalysis? analysis = null)
    {
        ArgumentNullException.ThrowIfNull(stored);

        var found = EditSound(id, LibraryChangeKind.MediaReplaced, (snapshot, sound) =>
        {
            stored.Keep();
            return sound with { Media = stored.Media, Analysis = LibraryRepair.Repair(analysis) ?? KnownAnalysis(snapshot, stored.Media) };
        });
        if (found)
        {
            SetMediaState(stored.Media, MediaState.Available);
        }

        return found;
    }

    /// <summary>
    /// Stores new measurements for every sound whose file has this content.
    /// </summary>
    /// <param name="sha256">The file's SHA-256 in lower case.</param>
    /// <param name="analysis">The measurements.</param>
    /// <returns>Whether any sound uses such a file.</returns>
    public bool UpdateAnalysis(string sha256, SoundAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);

        var usable = LibraryRepair.Repair(analysis);
        return Edit(snapshot =>
        {
            var sounds = snapshot.SoundsWithContent(sha256).Select(sound => sound.Id).ToImmutableArray();
            if (sounds.IsEmpty)
            {
                return null;
            }

            var updated = snapshot.Sounds.Select(sound => sound.Media?.Sha256 == sha256 ? sound with { Analysis = usable } : sound);
            return (snapshot.Document with { Sounds = [.. updated] }, new(LibraryChangeKind.AnalysisUpdated, sounds, []));
        });
    }

    /// <summary>
    /// Renames a sound. The name is cleaned; an empty one becomes the imported file's name.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="name">The new name.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool RenameSound(SoundId id, string? name) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { Name = LibraryNames.ForSound(name, sound.Media) });

    /// <summary>
    /// Sets a sound's own volume.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="volumeDb">The volume in dB, brought into the range of <see cref="Sound.VolumeDb"/>.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool SetSoundVolume(SoundId id, double volumeDb) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { VolumeDb = LibraryRepair.RepairVolume(volumeDb) });

    /// <summary>
    /// Sets whether to even out a sound's loudness.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="normalize">The choice, or <see langword="null"/> to follow the settings.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool SetSoundNormalize(SoundId id, bool? normalize) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { Normalize = normalize });

    /// <summary>
    /// Makes a sound one of the user's favorites, or takes it from them.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="isFavorite">Whether it is a favorite.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool SetSoundFavorite(SoundId id, bool isFavorite) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { IsFavorite = isFavorite ? true : null });

    /// <summary>
    /// Sets how a sound plays.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="play">The settings.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool SetSoundPlay(SoundId id, SoundPlaySettings play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { Play = play == SoundPlaySettings.Default ? null : play });
    }

    /// <summary>
    /// Sets which part of a sound plays, and its fades.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="trim">The part. Times out of range are brought into it. <see langword="null"/> for all of it.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool SetSoundTrim(SoundId id, SoundTrim? trim) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { Trim = SoundTrim.Repair(trim) });

    /// <summary>
    /// Sets a sound's hotkey. Whether something else has the same one is not looked at.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="hotkey">The hotkey, or <see langword="null"/> for none.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool SetSoundHotkey(SoundId id, HotkeySetting? hotkey) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (_, sound) => sound with { Hotkey = hotkey });

    /// <summary>
    /// Sets everything that makes up how a sound is shown, in one step.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="color">One of <see cref="SoundPalette.Names"/>, or <see langword="null"/> for an automatic colour.</param>
    /// <param name="emoji">The emoji, or <see langword="null"/>. Only the first character is taken.</param>
    /// <param name="image">The picture, or <see langword="null"/>: one a sound has already, or one just stored in
    /// <see cref="Images"/> and not disposed yet.</param>
    /// <returns>Whether the library has the sound.</returns>
    /// <exception cref="ArgumentException">The picture is not one of this library.</exception>
    public bool SetSoundLook(SoundId id, string? color, string? emoji, SoundImage? image) =>
        EditSound(id, LibraryChangeKind.SoundsEdited, (snapshot, sound) =>
        {
            // Marked as kept in any case, because a sound that uses it too may let go of it any moment.
            if (image is not null && !Images.TryKeep(image) && !snapshot.Uses(image))
            {
                throw new ArgumentException("The picture is not stored in this library.", nameof(image));
            }

            return sound with { Color = color, Emoji = LibraryNames.ForEmoji(emoji), Image = image };
        });

    /// <summary>
    /// Removes sounds, also from every board. Their files stay until a later open; see the remarks on
    /// <see cref="SoundLibrary"/>.
    /// </summary>
    /// <param name="ids">The sounds. Unknown ones are ignored.</param>
    /// <returns>How many sounds were removed.</returns>
    public int RemoveSounds(IEnumerable<SoundId> ids)
    {
        var requested = ids.ToHashSet();
        var removed = ImmutableArray<SoundId>.Empty;
        Edit(snapshot =>
        {
            removed = [.. snapshot.Sounds.Where(sound => requested.Contains(sound.Id)).Select(sound => sound.Id)];
            if (removed.IsEmpty)
            {
                return null;
            }

            var changedBoards = ImmutableArray.CreateBuilder<BoardId>();
            var boards = snapshot.Boards.Select(board =>
            {
                var items = board.Items.RemoveAll(item => requested.Contains(item.Sound));
                if (items.Length == board.Items.Length)
                {
                    return board;
                }

                changedBoards.Add(board.Id);
                return board with { Items = items };
            }).ToImmutableArray();
            var document = snapshot.Document with
            {
                Sounds = snapshot.Sounds.RemoveAll(sound => requested.Contains(sound.Id)),
                Boards = boards,
            };
            return (document, new(LibraryChangeKind.SoundsRemoved, removed, changedBoards.ToImmutable()));
        });
        return removed.Length;
    }

    /// <summary>
    /// Adds an empty board after the others.
    /// </summary>
    /// <param name="name">The name; "Board" and a number if empty.</param>
    /// <returns>The board.</returns>
    public Board AddBoard(string? name = null)
    {
        Board board = null!;
        Edit(snapshot =>
        {
            board = new() { Id = BoardId.New(), Name = LibraryNames.ForBoard(name, snapshot.Boards.Length) };
            return (snapshot.Document with { Boards = snapshot.Boards.Add(board) }, new(LibraryChangeKind.BoardsChanged, [], [board.Id]));
        });
        return board;
    }

    /// <summary>
    /// Renames a board.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <param name="name">The new name; "Board" and a number if empty.</param>
    /// <returns>Whether the library has the board.</returns>
    public bool RenameBoard(BoardId id, string? name) =>
        EditBoard(id, (snapshot, board) => board with { Name = LibraryNames.ForBoard(name, snapshot.Boards.IndexOf(board)) });

    /// <summary>
    /// Moves a board to another position.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <param name="index">The position it has afterwards, brought into range.</param>
    /// <returns>Whether the library has the board.</returns>
    public bool MoveBoard(BoardId id, int index) => Edit(snapshot =>
    {
        var from = IndexOf(snapshot, id);
        if (from < 0)
        {
            return null;
        }

        var to = Math.Clamp(index, 0, snapshot.Boards.Length - 1);
        var document = from == to
            ? snapshot.Document
            : snapshot.Document with { Boards = snapshot.Boards.RemoveAt(from).Insert(to, snapshot.Boards[from]) };
        return (document, new(LibraryChangeKind.BoardsChanged, [], [id]));
    });

    /// <summary>
    /// Removes a board. Its sounds stay in the library.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <returns>Whether the library had the board.</returns>
    public bool RemoveBoard(BoardId id) => Edit(snapshot =>
    {
        var index = IndexOf(snapshot, id);
        return index < 0
            ? null
            : (snapshot.Document with { Boards = snapshot.Boards.RemoveAt(index) }, new(LibraryChangeKind.BoardsChanged, [], [id]));
    });

    /// <summary>
    /// Puts exactly these sounds on a board, in this order.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <param name="sounds">The sounds. Unknown ones and repeats are left out.</param>
    /// <returns>Whether the library has the board.</returns>
    public bool SetBoardSounds(BoardId id, IEnumerable<SoundId> sounds)
    {
        ArgumentNullException.ThrowIfNull(sounds);

        var order = sounds.Distinct().ToList();
        return EditBoard(id, (snapshot, board) =>
        {
            // Items already there are moved, not made again, to keep what a newer build stored in them.
            var present = board.Items.ToDictionary(item => item.Sound);
            var items = order
                .Where(sound => snapshot.IndexOf(sound) >= 0)
                .Select(sound => present.GetValueOrDefault(sound) ?? new BoardItem { Sound = sound })
                .ToImmutableArray();
            return items.SequenceEqual(board.Items) ? board : board with { Items = items };
        });
    }

    /// <summary>
    /// Puts a sound at the end of a board, unless it is on it already.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <param name="sound">The sound.</param>
    /// <returns>Whether the library has the board and the sound.</returns>
    public bool AddToBoard(BoardId id, SoundId sound) => EditBoard(id, (snapshot, board) =>
        snapshot.IndexOf(sound) < 0 ? null
        : board.Items.Any(item => item.Sound == sound) ? board
        : board with { Items = board.Items.Add(new() { Sound = sound }) });

    /// <summary>
    /// Takes a sound off a board, without touching the others. It stays in the library.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <param name="sound">The sound. Nothing happens if it is not on the board.</param>
    /// <returns>Whether the library has the board.</returns>
    public bool RemoveFromBoard(BoardId id, SoundId sound) => EditBoard(id, (_, board) =>
        IndexOf(board, sound) is var index and >= 0 ? board with { Items = board.Items.RemoveAt(index) } : board);

    /// <summary>
    /// Moves a sound to another place on a board, without touching the others. Sounds that were added in the
    /// meantime stay, which writing back a whole list read earlier would not ensure.
    /// </summary>
    /// <param name="id">The board.</param>
    /// <param name="sound">The sound.</param>
    /// <param name="before">The sound to put it in front of, or <see langword="null"/> for the end.</param>
    /// <returns>Whether the board has both sounds. If not, nothing was changed.</returns>
    public bool MoveInBoard(BoardId id, SoundId sound, SoundId? before = null) => EditBoard(id, (_, board) =>
    {
        var from = IndexOf(board, sound);
        var to = before is null ? board.Items.Length : IndexOf(board, before.Value);
        if (from < 0 || to < 0)
        {
            return null;
        }

        // Taking the sound out moves everything behind it one place forward.
        to -= to > from ? 1 : 0;
        return to == from ? board : board with { Items = board.Items.RemoveAt(from).Insert(to, board.Items[from]) };
    });

    /// <summary>
    /// Gets whether a sound's file can be played, as far as is known.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <returns>The state.</returns>
    public MediaState GetMediaState(SoundId id)
    {
        if (!_snapshot.TryGetSound(id, out var sound))
        {
            return MediaState.Unknown;
        }

        lock (_gate)
        {
            return StateOf(sound);
        }
    }

    /// <summary>
    /// Records what decoding found out about a file: that it is damaged or that this PC cannot decode it.
    /// </summary>
    /// <param name="media">The file.</param>
    /// <param name="state">The state for every sound that uses the file.</param>
    public void SetMediaState(SoundMedia media, MediaState state)
    {
        ArgumentNullException.ThrowIfNull(media);

        ImmutableArray<SoundId> affected;
        lock (_gate)
        {
            if (_mediaStates.TryGetValue(media.FileName, out var current) && current == state)
            {
                return;
            }

            _mediaStates[media.FileName] = state;
            affected = [.. _snapshot.Sounds.Where(sound => sound.Media?.FileName == media.FileName).Select(sound => sound.Id)];
        }

        if (!affected.IsEmpty)
        {
            MediaStateChanged?.Invoke(this, new(state, affected));
        }
    }

    /// <summary>
    /// Looks again whether one sound's file is there, for example when a missing sound is played.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <returns>The state. A damaged or unsupported file whose length is right counts as available again
    /// until it is decoded.</returns>
    public MediaState CheckMedia(SoundId id)
    {
        if (_snapshot.TryGetSound(id, out var sound) && sound.Media is { } media)
        {
            SetMediaState(media, Media.Check(media));
        }

        return GetMediaState(id);
    }

    /// <summary>
    /// Looks again whether every sound's file is there, as <see cref="CheckMedia"/> does for one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>A task that completes when every file was looked at.</returns>
    public Task CheckAllMediaAsync(CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            foreach (var media in _snapshot.Sounds.Select(sound => sound.Media).OfType<SoundMedia>().DistinctBy(media => media.FileName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                SetMediaState(media, Media.Check(media));
            }
        },
        cancellationToken);

    /// <summary>
    /// Gives a sound its file back from a file the user picked. A file with the content the sound had
    /// restores every sound that uses it. A file with different content is only taken after the user
    /// confirmed it; the sound then has no analysis until it is decoded, unless another sound has that content.
    /// </summary>
    /// <param name="id">The sound.</param>
    /// <param name="path">The file.</param>
    /// <param name="acceptDifferentContent">Whether the user confirmed that the content may differ.</param>
    /// <param name="cancellationToken">Cancels copying the file.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="NotSupportedException">The content differs and the extension is not in <see cref="MediaFormats"/>.</exception>
    /// <exception cref="IOException">The file could not be read or stored.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a file was denied.</exception>
    public async Task<RelinkOutcome> RelinkFromFileAsync(
        SoundId id,
        string path,
        bool acceptDifferentContent = false,
        CancellationToken cancellationToken = default)
    {
        if (!_snapshot.TryGetSound(id, out var sound))
        {
            return RelinkOutcome.UnknownSound;
        }

        // Compared only once it is stored, so what was compared is what is kept. If it is not taken,
        // disposing it deletes it again.
        using var stored = await Media.StoreAsync(path, sound.Media, cancellationToken).ConfigureAwait(false);
        if (stored.Media.Sha256 == sound.Media?.Sha256)
        {
            return RelinkOutcome.Relinked;
        }

        if (!acceptDifferentContent)
        {
            return RelinkOutcome.DifferentContent;
        }

        return ReplaceMedia(id, stored) ? RelinkOutcome.Relinked : RelinkOutcome.UnknownSound;
    }

    /// <summary>
    /// Looks in a folder and its subfolders for the files of missing and damaged sounds, whatever they
    /// are called now, and copies those it finds. Only a file with exactly the same content is taken.
    /// </summary>
    /// <param name="folder">The folder to look in.</param>
    /// <param name="cancellationToken">Cancels the search. Files found until then are kept.</param>
    /// <returns>How many sounds were restored.</returns>
    /// <exception cref="IOException">The folder does not exist, or a found file could not be stored.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the media folder was denied.</exception>
    public Task<FolderRelinkResult> RelinkFromFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ThrowIfReadOnly();
        return Task.Run(() => RelinkFromFolderCoreAsync(folder, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Saves every change made so far, without the usual delay.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting. The save itself continues.</param>
    /// <returns>A task that completes when the changes are on disk, and fails if they could not be saved.</returns>
    public Task FlushAsync(CancellationToken cancellationToken = default) => SaveNowAsync().WaitAsync(cancellationToken);

    /// <summary>
    /// Saves the last changes and closes the library. It does not throw if saving fails; call
    /// <see cref="FlushAsync"/> first to find out.
    /// </summary>
    /// <returns>A task that completes when another copy of the program can open the library.</returns>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await _saveTimer.DisposeAsync().ConfigureAwait(false);
        await SaveInBackgroundAsync().ConfigureAwait(false);

        // Taken so that no save is running, and marked so that a late one does nothing.
        await _saveGate.WaitAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _closed = true;
        }

        _saveGate.Release();
        foreach (var folder in _folders)
        {
            folder.Close();
        }

        _store.Dispose();
        if (_lock is not null)
        {
            await _lock.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<SoundLibrary> OpenCoreAsync(string directory, TimeProvider clock, Action<string> log, CancellationToken cancellationToken)
    {
        var (lockFile, reason) = TakeLock(directory);
        var store = LibraryJson.CreateStore(Path.Combine(directory, DocumentFileName), readOnly: lockFile is null);
        try
        {
            var load = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (reason == LibraryReadOnlyReason.None && store.IsReadOnly)
            {
                reason = load.Outcome == DocumentLoadOutcome.TooLarge ? LibraryReadOnlyReason.TooLarge : LibraryReadOnlyReason.NewerVersion;
            }

            var (document, repairs) = LibraryRepair.Apply(load.Document);
            var library = new SoundLibrary(directory, store, lockFile, clock, log, document, reason);

            var deleted = 0;
            var keptAs = load.KeptAs;
            if (reason == LibraryReadOnlyReason.None)
            {
                // Sounds were lost, but their files may still be wanted. The next load is a normal one again,
                // so only this copy keeps it from deleting them. Without library.json, what the last save
                // added is lost too.
                if (LibraryRepair.LostFiles(load.Document, document)
                    || (load.Outcome == DocumentLoadOutcome.RecoveredFromPreviousCopy && keptAs is null))
                {
                    var copy = store.KeepCopyAside();
                    keptAs ??= copy;
                }

                store.DeleteAbandonedTempFiles();
                var isClean = load.Outcome == DocumentLoadOutcome.Loaded && repairs == 0;
                var sounds = isClean ? await FindSoundsWithFilesAsync(document, store, cancellationToken).ConfigureAwait(false) : null;

                // What a backup names stays as long as the backup does. If one cannot be read, everything stays.
                var backedUp = sounds is null ? null : BackupStore.FindHashes(BackupStore.FolderFor(directory));
                deleted = library.Media.Sweep(FindUsedHashes(Path.Combine(directory, MediaFolderName), sounds?.Select(sound => sound.Media!.Sha256), backedUp))
                    + library.Images.Sweep(FindUsedHashes(Path.Combine(directory, ImageFolderName), sounds?.Select(sound => sound.Image?.Sha256).OfType<string>(), backedUp));
            }

            library.OpenReport = new(load.Outcome, keptAs, reason, repairs, deleted);
            library.Start(needsSave: load.NeedsSave || repairs > 0);
            if (load.Outcome is not (DocumentLoadOutcome.Loaded or DocumentLoadOutcome.NothingSaved)
                || reason != LibraryReadOnlyReason.None || repairs > 0 || deleted > 0)
            {
                log($"Library opened: {load.Outcome}, read-only: {reason}, repairs: {repairs}, files deleted: {deleted}, a copy was kept: {(keptAs is null ? "no" : "yes")}.");
            }

            return library;
        }
        catch
        {
            store.Dispose();
            if (lockFile is not null)
            {
                await lockFile.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>
    /// Takes the lock of a library without opening it, so that nothing else can change the library meanwhile.
    /// </summary>
    /// <returns>The lock, to be disposed.</returns>
    /// <exception cref="IOException">Another copy of the program has the library open, or the folder cannot be written to.</exception>
    internal static FileStream LockFolder(string directory) =>
        TakeLock(directory) is { Lock: { } taken } ? taken : throw new IOException("The library is in use, or its folder cannot be written to.");

    // The operating system releases the lock when the process ends, even in a crash.
    private static (FileStream? Lock, LibraryReadOnlyReason Reason) TakeLock(string directory)
    {
        var path = Path.Combine(directory, LockFileName);
        try
        {
            Directory.CreateDirectory(directory);
            return (new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose), LibraryReadOnlyReason.None);
        }
        catch (IOException) when (File.Exists(path))
        {
            return (null, LibraryReadOnlyReason.InUseElsewhere);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, LibraryReadOnlyReason.FolderNotWritable);
        }
    }

    // Every sound whose files must stay, or null when this cannot be known for certain and everything must stay.
    private static async Task<List<Sound>?> FindSoundsWithFilesAsync(
        LibraryDocument document,
        JsonDocumentStore<LibraryDocument> store,
        CancellationToken cancellationToken)
    {
        // A newer build may refer to files in ways this one does not know.
        if (document.SchemaVersion > LibraryDocument.CurrentSchemaVersion)
        {
            return null;
        }

        // After a reset the next load is a normal one again, but the unreadable file that was kept may
        // still be repaired by hand, and it needs its sounds. They stay as long as it does.
        var name = Path.GetFileName(store.FilePath);
        if (Directory.EnumerateFiles(Path.GetDirectoryName(store.FilePath)!, name + "*")
            .Any(path => path.Contains(JsonDocumentStore<LibraryDocument>.UnreadableSuffix, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var (isReadableOrAbsent, previous) = await store.ReadPreviousCopyAsync(cancellationToken).ConfigureAwait(false);
        if (!isReadableOrAbsent
            || previous?.SchemaVersion > LibraryDocument.CurrentSchemaVersion
            || (previous is not null && LibraryRepair.Apply(previous).Repairs > 0))
        {
            return null;
        }

        // The program never makes a sound without a file, so one of the stored files may belong to it, as
        // after a hand edit that misspelled a key.
        var sounds = document.Sounds.Concat(previous?.Sounds ?? []).ToList();
        return sounds.Exists(sound => sound.Media is null) ? null : sounds;
    }

    // The hashes of the files in one folder that must stay, or null when everything must stay. By content
    // alone, so that a wrong extension in the document costs no file.
    private static HashSet<string>? FindUsedHashes(string folder, IEnumerable<string>? hashes, HashSet<string>? backedUp)
    {
        if (hashes is null || backedUp is null)
        {
            return null;
        }

        // While a file is missing, a stored file nobody names may be the one that should be named, as after
        // a hand edit that changed a hash.
        var used = hashes.ToHashSet(StringComparer.Ordinal);
        var present = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        if (!used.All(present.Contains))
        {
            return null;
        }

        // A file that only a backup misses says nothing about the others.
        used.UnionWith(backedUp);
        return used;
    }

    // Sounds with the same content share their measurements, because the content is decoded only once.
    private static SoundAnalysis? KnownAnalysis(LibrarySnapshot snapshot, SoundMedia media) =>
        snapshot.SoundsWithContent(media.Sha256).Select(sound => sound.Analysis).FirstOrDefault(analysis => analysis?.IsCurrent == true);

    private static int IndexOf(LibrarySnapshot snapshot, BoardId? id)
    {
        for (var i = 0; i < snapshot.Boards.Length; i++)
        {
            if (snapshot.Boards[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    private static int IndexOf(Board board, SoundId sound)
    {
        for (var i = 0; i < board.Items.Length; i++)
        {
            if (board.Items[i].Sound == sound)
            {
                return i;
            }
        }

        return -1;
    }

    private void Start(bool needsSave)
    {
        lock (_gate)
        {
            foreach (var media in _snapshot.Sounds.Select(sound => sound.Media).OfType<SoundMedia>())
            {
                if (!_mediaStates.ContainsKey(media.FileName))
                {
                    _mediaStates.Add(media.FileName, Media.Check(media));
                }
            }

            if (needsSave && ReadOnlyReason == LibraryReadOnlyReason.None)
            {
                _version++;
                _saveStatus = LibrarySaveStatus.Pending;
                ScheduleSave();
            }
        }
    }

    private MediaState StateOf(Sound sound) =>
        sound.Media is { } media ? _mediaStates.GetValueOrDefault(media.FileName, MediaState.Missing) : MediaState.Missing;

    // Called by the media store when a file it verified is in place.
    private bool OnMediaStored(SoundMedia media)
    {
        // A file this PC cannot decode is no better for being stored again.
        bool isUnsupported;
        lock (_gate)
        {
            isUnsupported = _mediaStates.GetValueOrDefault(media.FileName) == MediaState.Unsupported;
        }

        if (!isUnsupported)
        {
            SetMediaState(media, MediaState.Available);
        }

        return _snapshot.Uses(media);
    }

    private async Task<FolderRelinkResult> RelinkFromFolderCoreAsync(string folder, CancellationToken cancellationToken)
    {
        // Reading every file would take far too long, so only those with a wanted length are hashed.
        var wanted = SoundsWithoutFile()
            .Select(sound => sound.Media)
            .OfType<SoundMedia>()
            .DistinctBy(media => media.FileName)
            .ToLookup(media => media.ByteLength);
        var stillWanted = wanted.SelectMany(media => media).Select(media => media.FileName).ToHashSet(StringComparer.Ordinal);
        var before = SoundsWithoutFile().Count;

        // Linked folders are skipped, because they can lead back to where the search came from.
        var files = new FileSystemEnumerable<(string Path, long Length)>(
            folder,
            (ref entry) => (entry.ToFullPath(), entry.Length),
            new() { RecurseSubdirectories = true, MaxRecursionDepth = MaxFolderDepth, IgnoreInaccessible = true, AttributesToSkip = 0 })
        {
            ShouldIncludePredicate = (ref entry) => !entry.IsDirectory,
            ShouldRecursePredicate = (ref entry) => (entry.Attributes & FileAttributes.ReparsePoint) == 0,
        };
        foreach (var (path, length) in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stillWanted.Count == 0)
            {
                break;
            }

            if (!wanted[length].Any(media => stillWanted.Contains(media.FileName)))
            {
                continue;
            }

            string hash;
            try
            {
                hash = await ContentFolder.HashFileAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // In use or not readable: the search goes on without it.
                continue;
            }

            foreach (var media in wanted[length].Where(media => media.Sha256 == hash && stillWanted.Contains(media.FileName)))
            {
                using var stored = await Media.StoreAsync(path, media, cancellationToken).ConfigureAwait(false);
                if (stored.Media.FileName == media.FileName)
                {
                    stillWanted.Remove(media.FileName);
                }
            }
        }

        var after = SoundsWithoutFile().Count;
        return new(Math.Max(before - after, 0), after);
    }

    private List<Sound> SoundsWithoutFile()
    {
        lock (_gate)
        {
            return [.. _snapshot.Sounds.Where(sound => StateOf(sound) is MediaState.Missing or MediaState.Damaged)];
        }
    }

    private bool EditSound(SoundId id, LibraryChangeKind kind, Func<LibrarySnapshot, Sound, Sound> edit) => Edit(snapshot =>
    {
        var index = snapshot.IndexOf(id);
        if (index < 0)
        {
            return null;
        }

        var sound = snapshot.Sounds[index];
        var edited = edit(snapshot, sound);
        var document = edited == sound ? snapshot.Document : snapshot.Document with { Sounds = snapshot.Sounds.SetItem(index, edited) };
        return (document, new(kind, [id], []));
    });

    // The edit returns null when it cannot be made.
    private bool EditBoard(BoardId id, Func<LibrarySnapshot, Board, Board?> edit) => Edit(snapshot =>
    {
        var index = IndexOf(snapshot, id);
        if (index < 0 || edit(snapshot, snapshot.Boards[index]) is not { } edited)
        {
            return null;
        }

        var document = edited == snapshot.Boards[index]
            ? snapshot.Document
            : snapshot.Document with { Boards = snapshot.Boards.SetItem(index, edited) };
        return (document, new(LibraryChangeKind.BoardsChanged, [], [id]));
    });

    // Every change goes through here. The edit returns null when what it should change does not exist,
    // and the same document when there is nothing to change.
    private bool Edit(Func<LibrarySnapshot, (LibraryDocument Document, LibraryChange Change)?> edit)
    {
        LibraryChange change;
        bool statusChanged;
        lock (_gate)
        {
            ThrowIfReadOnly();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (edit(_snapshot) is not { } result)
            {
                return false;
            }

            if (ReferenceEquals(result.Document, _snapshot.Document))
            {
                return true;
            }

            change = result.Change;
            _snapshot = new(result.Document);
            _version++;

            // After a failed save the status stays Failed until a save works.
            statusChanged = _saveStatus == LibrarySaveStatus.Saved;
            _saveStatus = statusChanged ? LibrarySaveStatus.Pending : _saveStatus;
            ScheduleSave();
        }

        Changed?.Invoke(this, change);
        if (statusChanged)
        {
            SaveStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    private void ThrowIfReadOnly()
    {
        if (ReadOnlyReason != LibraryReadOnlyReason.None)
        {
            throw new LibraryReadOnlyException(ReadOnlyReason);
        }
    }

    // Called with the lock held.
    private void ScheduleSave()
    {
        _unsavedSince ??= _clock.GetTimestamp();
        var latest = MaxSaveDelay - _clock.GetElapsedTime(_unsavedSince.Value);
        var delay = latest < SaveDelay ? latest : SaveDelay;
        _saveTimer.Change(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    private async Task SaveInBackgroundAsync()
    {
        try
        {
            await SaveNowAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Whatever it was, the program goes on with the library in memory, and the status shows it.
            _log($"Saving the library failed: {exception.GetType().Name}.");
        }
    }

    private async Task SaveNowAsync()
    {
        Exception? error = null;
        bool statusChanged;
        await _saveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            LibraryDocument document;
            long version;
            lock (_gate)
            {
                if (_closed || _version == _savedVersion)
                {
                    return;
                }

                document = _snapshot.Document;
                version = _version;
                _unsavedSince = null;
            }

            try
            {
                await _store.SaveAsync(document).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                error = exception;
            }

            lock (_gate)
            {
                var status = LibrarySaveStatus.Failed;
                if (error is null)
                {
                    _savedVersion = version;
                    _failedSaves = 0;
                    status = _version == version ? LibrarySaveStatus.Saved : LibrarySaveStatus.Pending;
                }
                else if (!_disposed)
                {
                    _saveTimer.Change(RetryDelays[Math.Min(_failedSaves, RetryDelays.Length - 1)], Timeout.InfiniteTimeSpan);
                    _failedSaves++;
                }

                statusChanged = _saveStatus != status;
                _saveStatus = status;
            }
        }
        finally
        {
            _saveGate.Release();
        }

        if (statusChanged)
        {
            SaveStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        if (error is not null)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }
}
