using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Soundboard;

/// <summary>
/// Dragging a tile with the mouse or a pen: to another place on its board, or onto a tab to add it there.
/// A finger scrolls instead, and the tile's menu can do the same.
/// </summary>
/// <remarks>
/// It stays inside the page, so it follows the pointer itself and is no drag and drop of Windows, which
/// would offer the tile to other programs.
/// </remarks>
internal sealed class TileDrag
{
    // Nobody holds the mouse quite still while clicking.
    private const double Threshold = 6;

    // How near to the edge of the view it starts to scroll, and how far it goes at most in one step.
    private const double EdgeSize = 40;
    private const double LargestStep = 18;
    private const double MarkWidth = 4;

    // What is dragged is small and below the pointer, so that it hides neither the mark nor a tab.
    private const double GhostScale = 0.6;
    private const double GhostOffset = 12;

    private readonly TileGrid _grid;
    private readonly ScrollViewer _scroller;
    private readonly TabStrip _tabs;
    private readonly Canvas _layer;
    private readonly Border _mark = new() { Name = "InsertionMark", Width = MarkWidth, CornerRadius = new(MarkWidth / 2) };

    // Only runs while the pointer is near the edge.
    private readonly DispatcherTimer _scrolling = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private SoundboardPageViewModel? _page;
    private TileViewModel? _tile;
    private IPointer? _pointer;
    private Point _start;
    private Point _position;
    private SoundTile? _ghost;
    private BoardTab? _tab;
    private int? _target;

    /// <param name="grid">The tiles.</param>
    /// <param name="scroller">What scrolls them.</param>
    /// <param name="tabs">The tabs.</param>
    /// <param name="layer">Covers the page, and shows what is dragged. It must not take the pointer.</param>
    public TileDrag(TileGrid grid, ScrollViewer scroller, TabStrip tabs, Canvas layer)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(layer);

        (_grid, _scroller, _tabs, _layer) = (grid, scroller, tabs, layer);
        _mark.Bind(Border.BackgroundProperty, layer.GetResourceObservable("SoundboardAccentBrush"));
        _scrolling.Tick += (_, _) => Scroll();

        // The tiles are buttons, which keep these to themselves.
        grid.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        grid.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        grid.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        grid.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Gets a value indicating whether a tile is being dragged.</summary>
    public bool IsDragging => _ghost is not null;

    /// <summary>
    /// Puts the tile back.
    /// </summary>
    public void Cancel()
    {
        var pointer = IsDragging ? _pointer : null;
        _scrolling.Stop();
        _layer.Children.Clear();
        _tile?.IsDragged = false;
        _tab?.IsDropTarget = false;
        (_page, _tile, _pointer, _ghost, _tab, _target) = (null, null, null, null, null, null);
        pointer?.Capture(null);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Cancel();
        if (e.Pointer.Type != PointerType.Touch
            && e.GetCurrentPoint(_grid).Properties.IsLeftButtonPressed
            && _grid.DataContext is SoundboardPageViewModel { CanEdit: true } page
            && (e.Source as Visual)?.FindAncestorOfType<SoundTile>(includeSelf: true) is { DataContext: TileViewModel tile })
        {
            (_page, _tile, _pointer) = (page, tile, e.Pointer);
            _start = e.GetPosition(_layer);
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_tile is null || e.Pointer != _pointer)
        {
            return;
        }

        _position = e.GetPosition(_layer);
        if (!IsDragging)
        {
            var way = _position - _start;
            if (Math.Abs(way.X) < Threshold && Math.Abs(way.Y) < Threshold)
            {
                return;
            }

            Begin(_tile);
        }

        Follow();
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (page, tile, tab, target, wasDragging) = (_page, _tile, _tab, _target, IsDragging);
        Cancel();
        if (!wasDragging || page is null || tile is null)
        {
            return;
        }

        e.Handled = true;
        if (tab is not null)
        {
            page.Add(tile.Id, tab);
        }
        else if (target is { } index)
        {
            page.Place(tile.Id, index < page.Tiles.Count ? page.Tiles[index].Id : null);
        }
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // The tile loses it to the grid when the drag begins.
        if (IsDragging && e.Source == _grid)
        {
            Cancel();
        }
    }

    private void Begin(TileViewModel tile)
    {
        // Now the tile knows that this is no click.
        _pointer!.Capture(_grid);
        tile.IsDragged = true;
        _ghost = new()
        {
            Name = "DraggedTile",
            DataContext = tile,
            Pictures = _page!.Pictures,
            Width = _grid.ActualTileSize.Width,
            Height = _grid.ActualTileSize.Height,
            Focusable = false,
            Opacity = 0.95,
            RenderTransform = new ScaleTransform(GhostScale, GhostScale),
            RenderTransformOrigin = RelativePoint.TopLeft,
        };
        _layer.Children.Add(_mark);
        _layer.Children.Add(_ghost);
    }

    private void Follow()
    {
        Canvas.SetLeft(_ghost!, _position.X + GhostOffset);
        Canvas.SetTop(_ghost!, _position.Y + GhostOffset);
        ShowTab(FindTab());
        ShowTarget(_tab is null ? FindTarget() : null);
        _scrolling.IsEnabled = _target is not null && GetScrollStep() != 0;
    }

    private void Scroll()
    {
        var before = _scroller.Offset;
        _scroller.Offset += new Vector(0, GetScrollStep());
        if (_scroller.Offset == before)
        {
            _scrolling.Stop();
            return;
        }

        _grid.UpdateLayout();
        ShowTarget(FindTarget());
    }

    // The nearer to the edge, or the further beyond it, the faster.
    private double GetScrollStep()
    {
        if (_layer.TranslatePoint(_position, _scroller) is not { } point)
        {
            return 0;
        }

        var above = EdgeSize - point.Y;
        var below = point.Y - (_scroller.Bounds.Height - EdgeSize);
        return above > 0 ? -Math.Min(above / 2, LargestStep) : below > 0 ? Math.Min(below / 2, LargestStep) : 0;
    }

    private BoardTab? FindTab()
    {
        foreach (var container in _tabs.GetRealizedContainers())
        {
            if (_layer.TranslatePoint(_position, container) is { } point
                && new Rect(container.Bounds.Size).Contains(point)
                && container.DataContext is BoardTab tab
                && _page!.CanAdd(_tile!.Id, tab))
            {
                return tab;
            }
        }

        return null;
    }

    private void ShowTab(BoardTab? tab)
    {
        if (tab != _tab)
        {
            _tab?.IsDropTarget = false;
            _tab = tab;
            _tab?.IsDropTarget = true;
        }
    }

    // Before which tile it would go. Only a board has an order of its own.
    private int? FindTarget()
    {
        if (_page!.OpenBoard is null
            || _layer.TranslatePoint(_position, _grid) is not { } point
            || _layer.TranslatePoint(_position, _scroller) is not { } inView
            || inView.Y < -EdgeSize
            || inView.Y > _scroller.Bounds.Height + EdgeSize)
        {
            return null;
        }

        var row = RowAt(point.Y);
        var column = Math.Clamp((int)Math.Round(point.X / (_grid.ActualTileSize.Width + TileGrid.Gap)), 0, _grid.Columns);
        return Math.Min((row * _grid.Columns) + column, _page.Tiles.Count);
    }

    private int RowAt(double y) => Math.Max(0, (int)((y + (TileGrid.Gap / 2)) / (_grid.ActualTileSize.Height + TileGrid.Gap)));

    private void ShowTarget(int? target)
    {
        _target = target;
        _mark.IsVisible = false;
        if (target is not { } index || _layer.TranslatePoint(_position, _grid) is not { } point)
        {
            return;
        }

        // The end of one row is also the start of the next one. The mark shows where the pointer is.
        var isAfter = index > 0 && (index == _page!.Tiles.Count || index / _grid.Columns > RowAt(point.Y));
        var tile = _grid.GetBounds(isAfter ? index - 1 : index);
        var x = isAfter ? tile.Right + (TileGrid.Gap / 2) : tile.Left - (TileGrid.Gap / 2);

        // Not over the tabs or the player when half of the row is out of view.
        var visible = tile.Intersect(_grid.GetViewport());
        if (visible.Height > 0 && _grid.TranslatePoint(new(x - (MarkWidth / 2), visible.Top), _layer) is { } corner)
        {
            Canvas.SetLeft(_mark, corner.X);
            Canvas.SetTop(_mark, corner.Y);
            _mark.Height = visible.Height;
            _mark.IsVisible = true;
        }
    }
}
