using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.ViewModels;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.Soundboard;

/// <summary>
/// A tab of the soundboard: all sounds, the favorites, or a board.
/// </summary>
internal sealed partial class BoardTab : ViewModelBase
{
    private BoardTab(string name, string? key, BoardId? board)
    {
        Name = name;
        Key = key;
        Board = board;
    }

    /// <summary>Gets the name on the tab.</summary>
    [ObservableProperty]
    public partial string Name { get; private set; }

    /// <summary>Gets or sets a value indicating whether a dragged sound would be dropped here.</summary>
    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    /// <summary>Gets the board, or <see langword="null"/> for the two tabs that are none.</summary>
    public BoardId? Board { get; }

    /// <summary>Gets what <see cref="WindowSettings.LastBoard"/> calls this tab.</summary>
    public string? Key { get; }

    /// <summary>Gets a value indicating whether this is the tab with the favorites.</summary>
    public bool IsFavorites => Key == WindowSettings.Favorites;

    /// <summary>Makes the tab with every sound.</summary>
    public static BoardTab ForAllSounds() => new(Texts.Soundboard_AllSounds, null, null);

    /// <summary>Makes the tab with the favorites.</summary>
    public static BoardTab ForFavorites() => new(Texts.Soundboard_Favorites, WindowSettings.Favorites, null);

    /// <summary>Makes the tab of a board.</summary>
    public static BoardTab For(Board board) => new(board.Name, board.Id.ToString(), board.Id);

    /// <summary>
    /// Takes over the board's name.
    /// </summary>
    public void Update(Board board) => Name = board.Name;
}
