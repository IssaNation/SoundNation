using System.Collections.ObjectModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Editor;
using SoundNation.App.Services;
using SoundNation.App.Soundboard;
using SoundNation.Audio;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The home page: the user's sounds on their boards, and the player bar under them.
/// </summary>
/// <remarks>
/// Everything shown is worked out again from the library's latest snapshot whenever that changed, and nothing
/// is ever written back from what is shown: each edit names the sounds it is about.
/// </remarks>
internal sealed partial class SoundboardPageViewModel : PageViewModel
{
    private readonly AppServices _services;

    // What the page shows now. Files that are being added change the library's own snapshot at any moment.
    private LibrarySnapshot _snapshot = LibrarySnapshot.Empty;

    // Every sound in it, whether it shows or not.
    private readonly Dictionary<SoundId, TileViewModel> _tiles = [];

    // Beside the program. See tools/starter-pack/make.py.
    private static readonly string StarterPackPath = Path.Combine(AppContext.BaseDirectory, "StarterSounds.snpack");

    // Those that play, as of the last frame.
    private readonly List<TileViewModel> _playing = [];
    private readonly DispatcherTimer _tileSizeTimer;
    private IDisposable? _poll;
    private long _frame;
    private BoardTab _openTab;

    // What the settings said last about the open tab. A profile can change it too.
    private string? _lastBoard;
    private bool _hasOpenedLastTab;
    private bool _isTabShownAnew;
    private Action? _act;

    public SoundboardPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        PlayerBar = new(services);
        Import = new(services);
        Packs = new(services);
        Tabs = [BoardTab.ForAllSounds(), BoardTab.ForFavorites()];
        _openTab = Tabs[0];
        TileSize = services.Settings.Current.Window.EffectiveTileSize;

        // The slider moves many times a second, and one save after it is enough.
        _tileSizeTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        _tileSizeTimer.Tick += (_, _) => SaveTileSize();
    }

    /// <summary>
    /// Raised when other sounds show because another tab was opened or the search changed, so that the page starts at the top.
    /// </summary>
    public event EventHandler? ViewChanged;

    /// <summary>Gets the player bar, which has a view model and a view of its own.</summary>
    public PlayerBarViewModel PlayerBar { get; }

    /// <summary>Gets the pictures of the sounds.</summary>
    public SoundPictures Pictures => _services.Pictures;

    /// <summary>Gets the adding of files.</summary>
    public SoundImport Import { get; }

    /// <summary>Gets the import and export of sound packs.</summary>
    public SoundPacks Packs { get; }

    /// <summary>Gets the tabs.</summary>
    public ObservableCollection<BoardTab> Tabs { get; }

    /// <summary>Gets the tiles that show.</summary>
    public TileList Tiles { get; } = [];

    /// <summary>Gets what plays and stops sounds.</summary>
    public Playback Playback => _services.Playback;

    /// <summary>
    /// Gets or sets how the user picks files. The page sets it, because only a window can ask.
    /// </summary>
    public Func<SoundPick, Task<IReadOnlyList<string>>> Pick { get; set; } = _ => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// Gets or sets the open tab, or <see langword="null"/> while the results of a search show, which come from
    /// all sounds. Opening a tab ends the search.
    /// </summary>
    public BoardTab? SelectedTab
    {
        get => IsSearching || _isTabShownAnew ? null : _openTab;
        set
        {
            // The tabs say null while they are rebuilt.
            if (value is null || value == SelectedTab)
            {
                return;
            }

            _openTab = value;
            _lastBoard = value.Key;
            _services.Settings.Save(settings => settings with { Window = settings.Window with { LastBoard = value.Key } });
            SearchText = "";
            OnPropertyChanged();
            OnViewChanged();
        }
    }

    /// <summary>Gets or sets what is searched for.</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>Gets a value indicating whether the results of a search show.</summary>
    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Gets how many sounds a search found, in words, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? SearchResult { get; private set; }

    /// <summary>Gets or sets the least width of a tile.</summary>
    [ObservableProperty]
    public partial double TileSize { get; set; }

    /// <summary>
    /// Gets why the library cannot be changed, or <see langword="null"/> if it can. It is the tooltip of
    /// everything that is disabled for it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial string? EditObstacle { get; private set; }

    /// <summary>Gets a value indicating whether the library can be changed.</summary>
    public bool CanEdit => EditObstacle is null;

    /// <summary>Gets what there is to say instead of sounds, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Gets what the user can do about it, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Hint { get; private set; }

    /// <summary>Gets the words on the message's button, or <see langword="null"/> for none.</summary>
    [ObservableProperty]
    public partial string? ActionText { get; private set; }

    /// <summary>Gets a value indicating whether the message has a second button, which adds the starter sounds.</summary>
    [ObservableProperty]
    public partial bool OffersStarterSounds { get; private set; }

    /// <summary>Gets where files that are dropped now would go, in words.</summary>
    public string DropText => EditObstacle ?? (IsSearching || OpenTab is { Board: null, IsFavorites: false }
        ? Texts.Soundboard_DropToAdd
        : Texts.Soundboard_DropToAddTo.With(OpenTab.Name));

    /// <summary>Gets the tab that is open, or would be without the search.</summary>
    public BoardTab OpenTab => _openTab;

    /// <summary>
    /// Gets the board whose sounds show and can be put in order, or <see langword="null"/>.
    /// </summary>
    public BoardId? OpenBoard => IsSearching ? null : _openTab.Board;

    // Where files go: the search shows all sounds, so files dropped on it go there too.
    private BoardTab ImportTab => IsSearching ? Tabs[0] : _openTab;

    public override void OnNavigatedTo()
    {
        _services.Session.StateChanged += OnSessionChanged;
        _services.Session.LibraryChanged += OnSessionChanged;
        _services.Settings.Changed += OnSettingsChanged;
        _services.Playback.LoadingChanged += OnLoadingChanged;
        _poll = _services.Poll.Register(OnFrame);
        Refresh();
        PlayerBar.OnNavigatedTo();
    }

    public override void OnNavigatedFrom()
    {
        _services.Session.StateChanged -= OnSessionChanged;
        _services.Session.LibraryChanged -= OnSessionChanged;
        _services.Settings.Changed -= OnSettingsChanged;
        _services.Playback.LoadingChanged -= OnLoadingChanged;
        _poll?.Dispose();
        _poll = null;
        if (_tileSizeTimer.IsEnabled)
        {
            SaveTileSize();
        }

        PlayerBar.OnNavigatedFrom();
    }

    /// <summary>
    /// Puts a sound in front of another one on the open board.
    /// </summary>
    /// <param name="sound">The sound.</param>
    /// <param name="before">The other one, or <see langword="null"/> for the end.</param>
    public void Place(SoundId sound, SoundId? before)
    {
        if (OpenBoard is { } board && sound != before)
        {
            Edit(library => library.MoveInBoard(board, sound, before));
        }
    }

    /// <summary>
    /// Moves a sound to another position on the open board.
    /// </summary>
    /// <param name="tile">The sound.</param>
    /// <param name="by">How many places, negative for forward.</param>
    public void Move(TileViewModel tile, int by)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (OpenBoard is not { } id)
        {
            _services.Notices.Show(Texts.Soundboard_MoveOnlyOnBoard);
            return;
        }

        // The board as it is now, not as it was drawn.
        if (!_services.Session.Snapshot.TryGetBoard(id, out var board))
        {
            return;
        }

        var items = board.Items;
        var from = Array.FindIndex([.. items], item => item.Sound == tile.Id);
        var to = Math.Clamp(from + by, 0, items.Length - 1);
        if (from >= 0 && to != from)
        {
            var before = to < from ? to : to + 1;
            Place(tile.Id, before < items.Length ? items[before].Sound : null);
        }
    }

    /// <summary>
    /// Tells whether a sound can be added to a tab.
    /// </summary>
    public bool CanAdd(SoundId sound, BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var snapshot = _services.Session.Snapshot;
        return tab.IsFavorites ? _tiles.TryGetValue(sound, out var tile) && !tile.IsFavorite
            : tab.Board is { } id && snapshot.TryGetBoard(id, out var board) && !board.Items.Any(item => item.Sound == sound);
    }

    /// <summary>
    /// Adds a sound to a board, or to the favorites. It also stays where it is.
    /// </summary>
    public void Add(SoundId sound, BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var isAdded = tab.IsFavorites ? Edit(library => library.SetSoundFavorite(sound, true))
            : tab.Board is { } board && Edit(library => library.AddToBoard(board, sound));
        if (isAdded && _tiles.TryGetValue(sound, out var tile))
        {
            _services.Notices.Show(Texts.Soundboard_IsOn.With(tile.Sound.Name, tab.Name));
        }
    }

    /// <summary>
    /// Takes a sound off the open tab: off a board or the favorites. In All sounds and in search results it
    /// deletes the sound, after asking.
    /// </summary>
    public async Task RemoveAsync(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var (id, name) = (tile.Id, tile.Sound.Name);
        if (OpenBoard is { } board)
        {
            var index = Tiles.IndexOf(id);
            SoundId? next = index >= 0 && index + 1 < Tiles.Count ? Tiles[index + 1].Id : null;
            if (Edit(library => library.RemoveFromBoard(board, id)))
            {
                _services.Notices.Show(Texts.Soundboard_IsOff.With(name, _openTab.Name), Texts.Soundboard_PutBack, () => Edit(library =>
                {
                    library.AddToBoard(board, id);
                    library.MoveInBoard(board, id, next);
                }));
            }
        }
        else if (SelectedTab is { IsFavorites: true })
        {
            if (Edit(library => library.SetSoundFavorite(id, false)))
            {
                _services.Notices.Show(Texts.Soundboard_NoFavorite.With(name), Texts.Soundboard_PutBack, () => Edit(library => library.SetSoundFavorite(id, true)));
            }
        }
        else
        {
            await DeleteAsync(tile);
        }
    }

    /// <summary>
    /// Deletes a sound from the library, after asking.
    /// </summary>
    public async Task DeleteAsync(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (!CheckCanEdit())
        {
            return;
        }

        var isConfirmed = await _services.Dialogs.ConfirmAsync(
            Texts.Common_DeleteNamed.With(tile.Sound.Name),
            Texts.Soundboard_DeleteText,
            Texts.Common_Delete);
        if (isConfirmed)
        {
            _services.Playback.Stop(tile.Id);
            Edit(library => library.RemoveSounds([tile.Id]));
        }
    }

    /// <summary>
    /// Makes a sound a favorite, or takes it from them.
    /// </summary>
    public void ToggleFavorite(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var isFavorite = !tile.IsFavorite;
        Edit(library => library.SetSoundFavorite(tile.Id, isFavorite));
    }

    /// <summary>
    /// Opens the dialog that changes a sound.
    /// </summary>
    /// <param name="tile">The sound.</param>
    /// <param name="onPlaying">Whether to open it at the hotkey and how the sound plays.</param>
    public Task EditAsync(TileViewModel tile, bool onPlaying = false)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return SoundEditor.ShowAsync(_services, tile.Id, onPlaying);
    }

    /// <summary>
    /// Asks for a name and adds a board.
    /// </summary>
    /// <param name="sound">A sound to put on it. The open tab then stays open; without one, the new board opens.</param>
    public async Task AddBoardAsync(SoundId? sound = null)
    {
        if (!CheckCanEdit() || await AskNameAsync(Texts.Soundboard_NewBoard, "", Texts.Soundboard_Add) is not { } name)
        {
            return;
        }

        Board? board = null;
        Edit(library =>
        {
            board = library.AddBoard(name);
            if (sound is { } id)
            {
                library.AddToBoard(board.Id, id);
            }
        });
        if (board is not null && sound is null)
        {
            SelectedTab = Tabs.FirstOrDefault(tab => tab.Board == board.Id);
        }
    }

    /// <summary>
    /// Asks for a new name for a board.
    /// </summary>
    public async Task RenameBoardAsync(BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.Board is { } board && CheckCanEdit() && await AskNameAsync(Texts.Soundboard_RenameBoard, tab.Name, Texts.Soundboard_Rename) is { } name)
        {
            Edit(library => library.RenameBoard(board, name));
        }
    }

    /// <summary>
    /// Gets how many places a board can move to the left and to the right.
    /// </summary>
    public (int Left, int Right) GetBoardRoom(BoardTab tab)
    {
        var boards = _services.Session.Snapshot.Boards;
        var index = Array.FindIndex([.. boards], board => board.Id == tab.Board);
        return index < 0 ? (0, 0) : (index, boards.Length - 1 - index);
    }

    /// <summary>
    /// Moves a board's tab.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <param name="by">How many places to the right, negative for left.</param>
    public void MoveBoard(BoardTab tab, int by)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var (left, right) = GetBoardRoom(tab);
        if (tab.Board is { } board && by >= -left && by <= right)
        {
            Edit(library => library.MoveBoard(board, left + by));
        }
    }

    /// <summary>
    /// Deletes a board, after asking. Its sounds stay.
    /// </summary>
    public async Task DeleteBoardAsync(BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.Board is { } board
            && CheckCanEdit()
            && await _services.Dialogs.ConfirmAsync(Texts.Soundboard_DeleteBoardTitle.With(tab.Name), Texts.Soundboard_DeleteBoardText, Texts.Common_Delete))
        {
            Edit(library => library.RemoveBoard(board));
        }
    }

    /// <summary>
    /// Adds files and folders to the open tab, and sound packs on boards of their own.
    /// </summary>
    /// <param name="paths">Their paths. None if what was dropped was no file.</param>
    public async Task DropAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var packs = paths.Where(IsPack).ToList();
        if (packs.Count == 0 || packs.Count < paths.Count)
        {
            await Import.AddAsync([.. paths.Where(path => !IsPack(path))], ImportTab, isDrop: true);
        }

        foreach (var pack in packs)
        {
            await ImportPackAsync(pack);
        }

        static bool IsPack(string path) => Path.GetExtension(path).Equals(SoundPack.Extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets the sounds on a tab, in their order.
    /// </summary>
    public IReadOnlyList<SoundId> SoundsOn(BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var snapshot = _services.Session.Snapshot;
        return tab.Board is not { } id
            ? [.. snapshot.Sounds.Where(sound => !tab.IsFavorites || sound.IsFavorite == true).Select(sound => sound.Id)]
            : snapshot.TryGetBoard(id, out var board) ? [.. board.Items.Select(item => item.Sound)] : [];
    }

    /// <summary>
    /// Exports the sounds on a tab as a pack.
    /// </summary>
    public Task ExportAsync(BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);

        // Whoever imports the pack gets a board with its name, next to their own tabs for all sounds and favorites.
        var name = tab.Board is not null ? tab.Name : tab.IsFavorites ? Texts.Pack_FavoritesName : Texts.Pack_AllSoundsName;
        return Packs.ExportAsync(name, SoundsOn(tab));
    }

    /// <summary>
    /// Lets the user pick a pack, and imports it.
    /// </summary>
    [RelayCommand]
    public async Task PickPackAsync()
    {
        if (CheckCanEdit() && await Pick(SoundPick.Pack) is [var path, ..])
        {
            await ImportPackAsync(path);
        }
    }

    /// <summary>
    /// Adds the sounds that come with SoundNation, on a board of their own.
    /// </summary>
    [RelayCommand]
    public async Task AddStarterSoundsAsync()
    {
        if (CheckCanEdit())
        {
            await ImportPackAsync(StarterPackPath, asks: false);
        }
    }

    /// <summary>
    /// Lets the user pick the file of a sound that has lost it.
    /// </summary>
    public async Task FindFileAsync(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (!CheckCanEdit() || await Pick(SoundPick.OneFile) is not [var path, ..] || _services.Session.Library is not { } library)
        {
            return;
        }

        var name = tile.Sound.Name;
        try
        {
            var outcome = await library.RelinkFromFileAsync(tile.Id, path);
            if (outcome == RelinkOutcome.DifferentContent)
            {
                var isAccepted = await _services.Dialogs.ConfirmAsync(
                    Texts.Soundboard_OtherFileTitle.With(name),
                    Texts.Soundboard_OtherFileText.With(Path.GetFileName(path), name),
                    Texts.Soundboard_OtherFileConfirm);
                if (!isAccepted)
                {
                    return;
                }

                outcome = await library.RelinkFromFileAsync(tile.Id, path, acceptDifferentContent: true);
            }

            if (outcome != RelinkOutcome.Relinked)
            {
                return;
            }

            // Only reading it shows whether it can be played.
            await _services.Session.Cache!.PreloadAsync([tile.Id]);
            _services.Notices.Show(library.GetMediaState(tile.Id) == MediaState.Available
                ? Texts.Soundboard_FileFound.With(name)
                : Texts.Soundboard_FileStillBroken.With(name));
        }
        catch (NotSupportedException)
        {
            _services.Notices.Show(Texts.File_UnknownExtension);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _services.Notices.Show(Texts.File_Unreadable);
        }
        catch (Exception exception) when (exception is LibraryReadOnlyException or ObjectDisposedException)
        {
            // The app is closing.
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(SelectedTab));
        OnViewChanged();
    }

    partial void OnTileSizeChanged(double value)
    {
        // Not while the constructor sets it.
        if (_tileSizeTimer is not null)
        {
            _tileSizeTimer.Stop();
            _tileSizeTimer.Start();
        }
    }

    private void SaveTileSize()
    {
        _tileSizeTimer.Stop();
        _services.Settings.Save(settings => settings with { Window = settings.Window with { TileSize = Math.Round(TileSize) } });
    }

    private void OnSessionChanged(object? sender, EventArgs e) => Refresh();

    // A search goes on, and ends on the other tab.
    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_hasOpenedLastTab && _services.Settings.Current.Window.LastBoard != _lastBoard)
        {
            RefreshTabs();
            if (!IsSearching)
            {
                OnViewChanged();
            }
        }
    }

    private void OnLoadingChanged(object? sender, SoundId id)
    {
        if (_tiles.TryGetValue(id, out var tile))
        {
            tile.SetLoading(_services.Playback.IsLoading(id));
        }
    }

    private void OnFrame(LiveFrame frame)
    {
        _frame++;
        foreach (var voice in frame.Voices)
        {
            if (voice.State != VoicePlayState.Ending
                && _services.Playback.TryGetSound(voice.Tag, out var id)
                && _tiles.TryGetValue(id, out var tile)
                && tile.Follow(voice, _frame))
            {
                _playing.Add(tile);
            }
        }

        for (var i = _playing.Count - 1; i >= 0; i--)
        {
            if (!_playing[i].EndFrame(_frame))
            {
                _playing.RemoveAt(i);
            }
        }
    }

    private void OnViewChanged()
    {
        ShowTiles();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh()
    {
        var session = _services.Session;
        EditObstacle = session.EditObstacle;
        _snapshot = session.Snapshot;
        RefreshTabs();
        RefreshTiles();
        ShowTiles();
    }

    // The tabs that stay are the same objects, so that they keep the keyboard focus.
    private void RefreshTabs()
    {
        var first = Tabs.Count(tab => tab.Board is null);
        var openIndex = Tabs.IndexOf(_openTab);
        for (var i = Tabs.Count - 1; i >= first; i--)
        {
            if (!_snapshot.TryGetBoard(Tabs[i].Board!.Value, out _))
            {
                Tabs.RemoveAt(i);
            }
        }

        for (var i = 0; i < _snapshot.Boards.Length; i++)
        {
            var board = _snapshot.Boards[i];
            var tab = Tabs.FirstOrDefault(tab => tab.Board == board.Id);
            if (tab is null)
            {
                Tabs.Insert(first + i, BoardTab.For(board));
            }
            else
            {
                tab.Update(board);
                if (Tabs.IndexOf(tab) is var index && index != first + i)
                {
                    Tabs.Move(index, first + i);
                }
            }
        }

        var last = _services.Settings.Current.Window.LastBoard;
        if (_services.Session.State == SessionState.Ready && (!_hasOpenedLastTab || last != _lastBoard))
        {
            _hasOpenedLastTab = true;
            _lastBoard = last;
            _openTab = Tabs.FirstOrDefault(tab => tab.Key == last) ?? _openTab;
        }
        else if (!Tabs.Contains(_openTab))
        {
            // It was deleted, so the one in its place opens.
            _openTab = Tabs[Math.Min(openIndex, Tabs.Count - 1)];
        }

        // The strip forgets its selection when the selected tab moves, and only takes a value that is another one.
        _isTabShownAnew = true;
        OnPropertyChanged(nameof(SelectedTab));
        _isTabShownAnew = false;
        OnPropertyChanged(nameof(SelectedTab));
    }

    private void RefreshTiles()
    {
        var library = _services.Session.Library;
        foreach (var sound in _snapshot.Sounds)
        {
            if (!_tiles.TryGetValue(sound.Id, out var tile))
            {
                tile = new(sound);
                _tiles.Add(sound.Id, tile);
            }

            tile.Update(sound, library!.GetMediaState(sound.Id), _services.Playback.IsLoading(sound.Id));
        }

        if (_tiles.Count > _snapshot.Sounds.Length)
        {
            foreach (var id in _tiles.Keys.Where(id => !_snapshot.TryGetSound(id, out _)).ToList())
            {
                _playing.Remove(_tiles[id]);
                _tiles.Remove(id);
            }
        }
    }

    private void ShowTiles()
    {
        List<TileViewModel> tiles;
        if (IsSearching)
        {
            var words = SoundSearch.WordsOf(SearchText);
            tiles = [.. _snapshot.Sounds.Where(sound => SoundSearch.Matches(sound.Name, words)).Select(sound => _tiles[sound.Id])];

            // The message in place of the sounds says that there are none.
            SearchResult = tiles.Count == 0 ? null : TextFormat.Count(tiles.Count, Texts.Common_SoundsOne, Texts.Common_SoundsOther);
        }
        else
        {
            var isOnTab = _openTab.Board is { } id && _snapshot.TryGetBoard(id, out var board)
                ? board.Items.Select(item => _tiles[item.Sound])
                : _snapshot.Sounds.Select(sound => _tiles[sound.Id]).Where(tile => !_openTab.IsFavorites || tile.IsFavorite);
            tiles = [.. isOnTab];
            SearchResult = null;
        }

        Tiles.Show(tiles);
        ShowMessage();
        OnPropertyChanged(nameof(DropText));
    }

    private void ShowMessage()
    {
        var session = _services.Session;
        (Message, Hint, ActionText, _act) = session.State switch
        {
            SessionState.Opening => (Texts.Soundboard_Opening, null, null, null),
            SessionState.Failed => (session.Failure, null, Texts.Common_TryAgain, session.Open),
            _ when Tiles.Count > 0 => (null, null, null, null),
            _ when IsSearching => (Texts.Soundboard_NothingFound.With(SearchText.Trim()), null, Texts.Soundboard_ClearSearch, () => SearchText = ""),
            _ when _snapshot.Sounds.IsEmpty => WithAdding(Texts.Soundboard_NoSounds, Texts.Soundboard_NoSoundsHint),
            _ when _openTab.IsFavorites => (
                Texts.Soundboard_NoFavorites,
                Texts.Soundboard_NoFavoritesHint,
                Texts.Soundboard_ShowAll,
                () => SelectedTab = Tabs[0]),
            _ => WithAdding(Texts.Soundboard_BoardEmpty, Texts.Soundboard_BoardEmptyHint),
        };

        OffersStarterSounds = session.State == SessionState.Ready && !IsSearching && _snapshot.Sounds.IsEmpty && CanEdit;

        (string?, string?, string?, Action?) WithAdding(string message, string hint) =>
            EditObstacle is { } obstacle ? (message, obstacle, null, null) : (message, hint, Texts.Soundboard_AddSounds, () => _ = AddFilesAsync());
    }

    // The commands of the page's buttons and tiles.
    [RelayCommand]
    private void Act() => _act?.Invoke();

    [RelayCommand]
    private Task AddFilesAsync() => PickAndAddAsync(SoundPick.Files);

    [RelayCommand]
    private Task AddFolderAsync() => PickAndAddAsync(SoundPick.Folder);

    [RelayCommand]
    private Task AddBoard() => AddBoardAsync();

    [RelayCommand]
    private void ToggleTileFavorite(TileViewModel tile) => ToggleFavorite(tile);

    /// <summary>
    /// Plays a sound for whoever hears it, also while the user listens to it alone.
    /// </summary>
    public void Play(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);

        if (tile.State == TileState.Listening)
        {
            Playback.Press(tile.Id);
        }
        else
        {
            ClickCommand.Execute(tile);
        }
    }

    // Plays it, or stops it if it plays. A sound whose file is gone may still play from memory; then a click stops it.
    [RelayCommand]
    private async Task ClickAsync(TileViewModel tile)
    {
        // What only the user hears must never go to others because the user wants to end it.
        if (tile.State == TileState.Listening)
        {
            Playback.StopPreview(tile.Id);
            return;
        }

        if (tile.State == TileState.Missing && _services.Session.Library is { } library)
        {
            // It may be back, for example on a drive that was plugged in again.
            await Task.Run(() => library.CheckMedia(tile.Id));
            tile.Update(tile.Sound, library.GetMediaState(tile.Id), _services.Playback.IsLoading(tile.Id));
        }

        if (tile.State is TileState.Missing or TileState.Damaged or TileState.Unsupported)
        {
            await ExplainAsync(tile);
        }
        else
        {
            _services.Playback.Press(tile.Id);
        }
    }

    private async Task ExplainAsync(TileViewModel tile)
    {
        var file = tile.Sound.Media?.OriginalFileName;
        var (reason, help) = tile.State switch
        {
            TileState.Missing => (Texts.Soundboard_CopyGone, Texts.Soundboard_CopyGoneHelp),
            TileState.Damaged => (Texts.Soundboard_CopyDamaged, Texts.Soundboard_CopyGoneHelp),
            _ => (Texts.Soundboard_FormatUnsupported, Texts.Soundboard_FormatUnsupportedHelp),
        };
        var text = $"{reason} {EditObstacle ?? help}";
        if (file is not null)
        {
            text += $"\n\n{Texts.Soundboard_AddedFrom.With(file)}";
        }

        var result = await _services.Dialogs.ShowAsync(new()
        {
            Title = Texts.Soundboard_CannotPlay.With(tile.Sound.Name),
            Content = new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            PrimaryButtonText = Texts.Soundboard_FindFile,
            IsPrimaryButtonEnabled = CanEdit,
            CloseButtonText = Texts.Common_Close,
            DefaultButton = CanEdit ? FAContentDialogButton.Primary : FAContentDialogButton.Close,
        });
        if (result == FAContentDialogResult.Primary)
        {
            await FindFileAsync(tile);
        }
    }

    private async Task PickAndAddAsync(SoundPick pick)
    {
        // The tab may be another one by the time the files are picked.
        var tab = ImportTab;
        if (CheckCanEdit() && await Pick(pick) is { Count: > 0 } paths)
        {
            await Import.AddAsync(paths, tab);
        }
    }

    private async Task ImportPackAsync(string path, bool asks = true)
    {
        var tab = SelectedTab;
        if (await Packs.ImportAsync(path, asks) is not { } board)
        {
            return;
        }

        Refresh();
        if (SelectedTab == tab)
        {
            Open();
            _services.Notices.Say(Texts.Soundboard_BoardAdded.With(board.Name));
        }
        else
        {
            // The user went on with something else, and must not press another sound than they meant to.
            _services.Notices.Show(Texts.Soundboard_BoardAdded.With(board.Name), Texts.Soundboard_OpenBoard, Open);
        }

        void Open() => SelectedTab = Tabs.FirstOrDefault(tab => tab.Board == board.Id);
    }

    private async Task<string?> AskNameAsync(string title, string name, string confirmText)
    {
        var box = new TextBox { Text = name, MaxLength = 200, PlaceholderText = Texts.Common_Name };
        AutomationProperties.SetName(box, Texts.Common_Name);
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = confirmText,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return await _services.Dialogs.ShowAsync(dialog) == FAContentDialogResult.Primary ? box.Text ?? "" : null;
    }

    private bool CheckCanEdit()
    {
        if (_services.Session.EditObstacle is not { } obstacle)
        {
            return true;
        }

        _services.Notices.Show(obstacle);
        return false;
    }

    // The library tells everybody a moment later. The page looks at once, so that the next key finds it up to date.
    private bool Edit(Action<SoundLibrary> edit)
    {
        if (!CheckCanEdit() || !_services.Session.TryEdit(edit))
        {
            return false;
        }

        Refresh();
        return true;
    }
}
