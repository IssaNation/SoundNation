using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Soundboard;

/// <summary>
/// The menus of a tile and of a tab. They are made when they open, from how things are then.
/// </summary>
/// <remarks>
/// What cannot be done now is disabled, not left out, so that everything stays where it was. When the whole
/// library cannot be changed, the disabled items say why.
/// </remarks>
internal sealed class SoundMenus(SoundboardPageViewModel page)
{
    /// <summary>
    /// Makes the menu of a tile.
    /// </summary>
    /// <param name="tile">The tile.</param>
    /// <param name="columns">How many tiles are beside each other.</param>
    public MenuFlyout ForTile(TileViewModel tile, int columns)
    {
        ArgumentNullException.ThrowIfNull(tile);

        var index = page.Tiles.IndexOf(tile.Id);
        var isBoard = page.OpenBoard is not null;
        var isFirst = index <= 0;
        var isLast = index == page.Tiles.Count - 1;
        var menu = new MenuFlyout();

        // A press may do something else to a sound that plays, such as pause it. This always stops it.
        menu.Items.Add(page.Playback.IsPlaying(tile.Id)
            ? Create("Stop", () => page.Playback.Stop(tile.Id))
            : Create("Play", () => page.Play(tile)));
        var isPreviewing = page.Playback.IsPreviewing(tile.Id);
        var listen = isPreviewing
            ? Create("Stop listening", () => page.Playback.StopPreview(tile.Id))
            : Create("Listen (only you hear it)", () => page.Playback.Preview(tile.Id));
        listen.IsEnabled = isPreviewing || !tile.IsBroken;
        menu.Items.Add(listen);
        if (tile.IsBroken)
        {
            menu.Items.Add(CreateEdit("Find file...", () => _ = page.FindFileAsync(tile)));
        }

        menu.Items.Add(CreateEdit("Edit...", () => _ = page.EditAsync(tile), new(Key.F2)));
        menu.Items.Add(CreateEdit("Hotkey and playing...", () => _ = page.EditAsync(tile, onPlaying: true)));
        menu.Items.Add(CreateEdit(tile.IsFavorite ? "Remove from favorites" : "Add to favorites", () => page.ToggleFavorite(tile)));

        var boards = CreateEdit("Add to board", null);
        foreach (var tab in page.Tabs.Where(tab => tab.Board is not null))
        {
            boards.Items.Add(CreateEdit(Escape(tab.Name), () => page.Add(tile.Id, tab), isPossible: page.CanAdd(tile.Id, tab)));
        }

        if (boards.Items.Count > 0)
        {
            boards.Items.Add(new Separator());
        }

        boards.Items.Add(CreateEdit("New board...", () => _ = page.AddBoardAsync(tile.Id)));
        menu.Items.Add(boards);

        if (isBoard)
        {
            var move = CreateEdit("Move", null);
            move.Items.Add(CreateEdit("Left", () => page.Move(tile, -1), new(Key.Left, KeyModifiers.Alt), !isFirst));
            move.Items.Add(CreateEdit("Right", () => page.Move(tile, 1), new(Key.Right, KeyModifiers.Alt), !isLast));
            move.Items.Add(CreateEdit("Up", () => page.Move(tile, -columns), new(Key.Up, KeyModifiers.Alt), !isFirst));
            move.Items.Add(CreateEdit("Down", () => page.Move(tile, columns), new(Key.Down, KeyModifiers.Alt), !isLast));
            move.Items.Add(CreateEdit("To the start", () => page.Move(tile, -page.Tiles.Count), isPossible: !isFirst));
            move.Items.Add(CreateEdit("To the end", () => page.Move(tile, page.Tiles.Count), isPossible: !isLast));
            menu.Items.Add(move);
        }

        menu.Items.Add(new Separator());
        if (isBoard)
        {
            menu.Items.Add(CreateEdit("Remove from this board", () => _ = page.RemoveAsync(tile), new(Key.Delete)));
        }

        var isDeleteKey = !isBoard && page.SelectedTab is not { IsFavorites: true };
        menu.Items.Add(CreateEdit("Delete sound...", () => _ = page.DeleteAsync(tile), isDeleteKey ? new(Key.Delete) : null));
        return menu;
    }

    /// <summary>
    /// Makes the menu of a tab.
    /// </summary>
    public MenuFlyout ForTab(BoardTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);

        var isBoard = tab.Board is not null;
        var (left, right) = page.GetBoardRoom(tab);

        // Also possible while the library cannot be changed.
        var export = Create("Export as a pack...", () => _ = page.ExportAsync(tab));
        export.IsEnabled = page.SoundsOn(tab).Count > 0;
        return new()
        {
            Items =
            {
                CreateEdit("New board...", () => _ = page.AddBoardAsync()),
                new Separator(),
                CreateEdit("Rename board...", () => _ = page.RenameBoardAsync(tab), new(Key.F2), isBoard),
                CreateEdit("Move left", () => page.MoveBoard(tab, -1), new(Key.Left, KeyModifiers.Alt), left > 0),
                CreateEdit("Move right", () => page.MoveBoard(tab, 1), new(Key.Right, KeyModifiers.Alt), right > 0),
                new Separator(),
                export,
                CreateEdit("Import a pack...", () => _ = page.PickPackAsync()),
                new Separator(),
                CreateEdit("Delete board...", () => _ = page.DeleteBoardAsync(tab), new(Key.Delete), isBoard),
            },
        };
    }

    // An underscore in a name would mark a letter to press.
    private static string Escape(string name) => name.Replace("_", "__", StringComparison.Ordinal);

    private static MenuItem Create(string text, Action? action, KeyGesture? key = null)
    {
        // The gesture is only shown. The page handles the key.
        var item = new MenuItem { Header = text, InputGesture = key };
        if (action is not null)
        {
            // After the menu has closed and given back the focus, which a dialog has to find where it was.
            item.Click += (_, _) => Dispatcher.UIThread.Post(action, DispatcherPriority.Input);
        }

        return item;
    }

    private MenuItem CreateEdit(string text, Action? action, KeyGesture? key = null, bool isPossible = true)
    {
        var item = Create(text, action, key);
        item.IsEnabled = page.CanEdit && isPossible;
        if (page.EditObstacle is { } obstacle)
        {
            ToolTip.SetTip(item, obstacle);
            ToolTip.SetShowOnDisabled(item, true);
            AutomationProperties.SetHelpText(item, obstacle);
        }

        return item;
    }
}
