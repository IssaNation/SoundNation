using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Soundboard;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The soundboard: the keys, the menus, and what is dragged over it or picked from the PC. What they do is
/// in the view model.
/// </summary>
internal sealed partial class SoundboardPage : UserControl
{
    /// <summary>What the file picker shows: the kinds of files that the library imports.</summary>
    internal static readonly string[] FilePatterns =
        ["*.wav", "*.mp3", "*.ogg", "*.oga", "*.opus", "*.flac", "*.m4a", "*.aac", "*.mp4", "*.wma", "*.webm"];

    private readonly TileDrag _drag;
    private SoundboardPageViewModel? _page;
    private TopLevel? _window;

    public SoundboardPage()
    {
        InitializeComponent();
        _drag = new(Tiles, TileScroller, Tabs, DragLayer);
        Tiles.Emptied += (_, _) => FocusWithoutTiles();
        Tabs.ContainerClearing += OnTabClearing;

        // Before the tabs take the arrow keys for themselves.
        Tabs.AddHandler(KeyDownEvent, OnTabsKeyDown, RoutingStrategies.Tunnel);
    }

    /// <inheritdoc/>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        _page?.ViewChanged -= OnViewChanged;
        _page = DataContext as SoundboardPageViewModel;
        _page?.ViewChanged += OnViewChanged;
        _page?.Pick = PickAsync;
        _page?.Packs.PickTarget = PickPackTargetAsync;
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // The whole window, so that Ctrl+F works wherever the focus is and files can be dropped anywhere.
        if (TopLevel.GetTopLevel(this) is { } window)
        {
            _window = window;
            window.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            DragDrop.SetAllowDrop(window, true);
            window.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            window.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
            window.AddHandler(DragDrop.DropEvent, OnDrop);
        }
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        _drag.Cancel();
        if (_window is { } window)
        {
            _window = null;
            window.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
            DragDrop.SetAllowDrop(window, false);
            window.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
            window.RemoveHandler(DragDrop.DragLeaveEvent, OnDragLeave);
            window.RemoveHandler(DragDrop.DropEvent, OnDrop);
        }
    }

    private static bool IsInDialog(object? source) =>
        (source as Visual)?.FindAncestorOfType<FAContentDialog>(includeSelf: true) is not null;

    private static List<string> PathsOf(IEnumerable<IStorageItem>? items) =>
        [.. (items ?? []).Select(item => item.TryGetLocalPath()).OfType<string>()];

    private void OnViewChanged(object? sender, EventArgs e) => Tiles.ScrollToTop();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (IsInDialog(e.Source))
        {
            return;
        }

        if (e is { Key: Key.F, KeyModifiers: KeyModifiers.Control })
        {
            SearchBox.Focus(NavigationMethod.Directional);
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _drag.IsDragging)
        {
            _drag.Cancel();
            e.Handled = true;
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _page is { SearchText.Length: > 0 })
        {
            _page.SearchText = "";
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Enter && _page is { Tiles.Count: > 0 })
        {
            Tiles.FocusTile(0);
            e.Handled = true;
        }
    }

    private void OnClearSearchClick(object? sender, RoutedEventArgs e)
    {
        _page?.SearchText = "";
        SearchBox.Focus();
    }

    // Before the command runs, which clears the search.
    private void OnMessageActionClick(object? sender, RoutedEventArgs e)
    {
        if (_page is { IsSearching: true })
        {
            SearchBox.Focus();
        }
    }

    private void OnTilesKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _page is null || e.Source is not SoundTile { DataContext: TileViewModel tile })
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Left, KeyModifiers.Alt):
                _page.Move(tile, -1);
                break;
            case (Key.Right, KeyModifiers.Alt):
                _page.Move(tile, 1);
                break;
            case (Key.Up, KeyModifiers.Alt):
                _page.Move(tile, -Tiles.Columns);
                break;
            case (Key.Down, KeyModifiers.Alt):
                _page.Move(tile, Tiles.Columns);
                break;
            case (Key.F2, KeyModifiers.None):
                _ = _page.EditAsync(tile);
                break;
            case (Key.Delete, KeyModifiers.None):
                _ = _page.RemoveAsync(tile);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnTileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_page is not null
            && (e.Source as Visual)?.FindAncestorOfType<SoundTile>(includeSelf: true) is { DataContext: TileViewModel tile } control)
        {
            new SoundMenus(_page).ForTile(tile, Tiles.Columns).ShowAt(control, showAtPointer: e.TryGetPosition(control, out _));
            e.Handled = true;
        }
    }

    private void OnTabsKeyDown(object? sender, KeyEventArgs e)
    {
        if (_page is null || e.Source is not TabStripItem { DataContext: BoardTab tab })
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.F2, KeyModifiers.None):
                _ = _page.RenameBoardAsync(tab);
                break;
            case (Key.Delete, KeyModifiers.None):
                _ = _page.DeleteBoardAsync(tab);
                break;
            case (Key.Left or Key.Right, KeyModifiers.Alt):
                _page.MoveBoard(tab, e.Key == Key.Left ? -1 : 1);

                // The strip makes another control for a tab that moved.
                Tabs.UpdateLayout();
                Tabs.ContainerFromItem(tab)?.Focus(NavigationMethod.Tab);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // The focus of a tab that goes away moves to the one that opens instead.
    private void OnTabClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (e.Container.IsKeyboardFocusWithin)
        {
            Dispatcher.UIThread.Post(() => Tabs.ContainerFromItem(_page?.SelectedTab!)?.Focus(NavigationMethod.Tab), DispatcherPriority.Input);
        }
    }

    private void OnTabContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_page is not null
            && (e.Source as Visual)?.FindAncestorOfType<TabStripItem>(includeSelf: true) is { DataContext: BoardTab tab } control)
        {
            new SoundMenus(_page).ForTab(tab).ShowAt(control, showAtPointer: e.TryGetPosition(control, out _));
            e.Handled = true;
        }
    }

    private void OnBoardMenuClick(object? sender, RoutedEventArgs e)
    {
        if (_page is not null)
        {
            var menu = new SoundMenus(_page).ForTab(_page.OpenTab);
            menu.Placement = PlacementMode.BottomEdgeAlignedRight;
            menu.ShowAt(BoardMenuButton);
        }
    }

    // Most mice have one wheel, and the tabs only go one way.
    private void OnTabsWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        TabScroller.Offset -= new Vector((e.Delta.X + e.Delta.Y) * 60, 0);
        e.Handled = true;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        // Also for what is no file: dropping it tells what to do instead.
        var isPossible = !IsInDialog(e.Source) && _page is { CanEdit: true };
        e.DragEffects = isPossible ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = !IsInDialog(e.Source);
        e.Handled = true;
    }

    private void OnDragLeave(object? sender, RoutedEventArgs e) => DropOverlay.IsVisible = false;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        if (_page is not null && !IsInDialog(e.Source))
        {
            _ = _page.DropAsync(PathsOf(e.DataTransfer.TryGetFiles()));
            e.Handled = true;
        }
    }

    private async Task<IReadOnlyList<string>> PickAsync(SoundPick pick)
    {
        if (_window?.StorageProvider is not { } storage)
        {
            return [];
        }

        if (pick == SoundPick.Folder)
        {
            return PathsOf(await storage.OpenFolderPickerAsync(new() { Title = Texts.Soundboard_PickFolder, AllowMultiple = true }));
        }

        return PathsOf(await storage.OpenFilePickerAsync(new()
        {
            Title = pick switch
            {
                SoundPick.OneFile => Texts.Soundboard_PickOneFile,
                SoundPick.Pack => Texts.Pack_ImportTitle,
                _ => Texts.Soundboard_AddSounds,
            },
            AllowMultiple = pick == SoundPick.Files,
            FileTypeFilter = [pick == SoundPick.Pack ? NewPackType() : new(Texts.Soundboard_SoundFiles) { Patterns = FilePatterns }],
        }));
    }

    private async Task<string?> PickPackTargetAsync(string name)
    {
        if (_window?.StorageProvider is not { } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new()
        {
            Title = Texts.Pack_ExportTitle,
            SuggestedFileName = name,
            DefaultExtension = SoundPack.Extension.TrimStart('.'),
            FileTypeChoices = [NewPackType()],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    private static FilePickerFileType NewPackType() => new(Texts.Soundboard_PackFiles) { Patterns = ["*" + SoundPack.Extension] };

    private void FocusWithoutTiles()
    {
        if (_page is { IsSearching: true })
        {
            SearchBox.Focus();
        }
        else if (_page is not null)
        {
            Tabs.ContainerFromItem(_page.OpenTab)?.Focus(NavigationMethod.Tab);
        }
    }
}
