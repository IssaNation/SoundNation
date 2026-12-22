using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;

namespace SoundNation.App.Soundboard;

/// <summary>
/// The grid of tiles. It has controls only for the tiles in view and a few around them, however many sounds
/// there are, and it knows the way around with the keyboard.
/// </summary>
/// <remarks>
/// The columns share the whole width, and every tile has the same size, so where a tile is can be worked out
/// without a control for it. Put it in an
/// <see cref="UnanchoredArea"/> in a <see cref="ScrollViewer"/>.
/// </remarks>
internal sealed class TileGrid : FAItemsRepeater
{
    public static readonly StyledProperty<double> TileSizeProperty = AvaloniaProperty.Register<TileGrid, double>(nameof(TileSize), 184);

    /// <summary>The space between two tiles.</summary>
    public const double Gap = 12;

    private const double LeastHeight = 112;

    private readonly FAUniformGridLayout _layout = new()
    {
        MinColumnSpacing = Gap,
        MinRowSpacing = Gap,
        ItemsStretch = FAUniformGridLayoutItemsStretch.None,
    };

    private TileList? _tiles;

    // Which tile has the keyboard focus while the list changes.
    private (TileViewModel Tile, int Index, bool IsInView, NavigationMethod Method)? _focused;

    public TileGrid()
    {
        Layout = _layout;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Content);
    }

    /// <summary>
    /// Raised when the tile with the keyboard focus went away and there is no other to give it to.
    /// </summary>
    public event EventHandler? Emptied;

    /// <summary>Gets or sets the least width of a tile. As many as fit are beside each other.</summary>
    public double TileSize
    {
        get => GetValue(TileSizeProperty);
        set => SetValue(TileSizeProperty, value);
    }

    /// <summary>Gets how many tiles are beside each other.</summary>
    public int Columns { get; private set; } = 1;

    /// <summary>Gets the size that each tile has.</summary>
    public Size ActualTileSize { get; private set; }

    private ScrollViewer? Scroller => this.FindAncestorOfType<ScrollViewer>();

    /// <summary>
    /// Gets where a tile is, whether or not it has a control now.
    /// </summary>
    public Rect GetBounds(int index)
    {
        var (row, column) = Math.DivRem(index, Columns);
        return new(new Point(column * (ActualTileSize.Width + Gap), row * (ActualTileSize.Height + Gap)), ActualTileSize);
    }

    /// <summary>
    /// Gets the part of the grid that can be seen.
    /// </summary>
    public Rect GetViewport() =>
        Scroller is { } scroller && scroller.TranslatePoint(default, this) is { } origin ? new(origin, scroller.Viewport) : new(Bounds.Size);

    /// <summary>
    /// Scrolls to the first tiles.
    /// </summary>
    public void ScrollToTop() => Scroller?.Offset = default;

    /// <summary>
    /// Gives a tile the keyboard focus, and scrolls to it.
    /// </summary>
    public void FocusTile(int index, NavigationMethod method = NavigationMethod.Directional)
    {
        if (_tiles is null || index < 0 || index >= _tiles.Count)
        {
            return;
        }

        if (Scroller is { } scroller)
        {
            var (tile, view) = (GetBounds(index), GetViewport());
            var by = tile.Top < view.Top ? tile.Top - view.Top : tile.Bottom > view.Bottom ? Math.Min(tile.Bottom - view.Bottom, tile.Top - view.Top) : 0;
            if (by != 0)
            {
                scroller.Offset += new Vector(0, by);
            }
        }

        UpdateLayout();

        // Not GetOrCreateElement: a control that it handed out makes the next change of the list fail.
        TryGetElement(index)?.Focus(method);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsFinite(availableSize.Width))
        {
            // The layout works out the columns in two ways that can differ by one, so it is told exactly.
            Columns = Math.Max(1, (int)((availableSize.Width + Gap) / (TileSize + Gap)));
            var size = new Size(((availableSize.Width + Gap) / Columns) - Gap - 0.01, Math.Max(LeastHeight, Math.Round(TileSize * 0.75)));
            if (size != ActualTileSize)
            {
                // Tiles of another size have to be put in other places. The layout works out the place of its
                // first tile again only when its own width or this space changed.
                ActualTileSize = size;
                _layout.MinColumnSpacing = _layout.MinColumnSpacing == Gap ? Gap + 0.001 : Gap;
            }

            _layout.MaximumRowsOrColumns = Columns;
            _layout.MinItemWidth = ActualTileSize.Width;
            _layout.MinItemHeight = ActualTileSize.Height;
        }

        return base.MeasureOverride(availableSize);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);

        // What a screen reader and the Tab key need to know about the tiles there are controls for.
        var viewTop = GetViewport().Top;
        var hasTabStop = KeyboardNavigation.GetTabOnceActiveElement(this) is Control stop && GetElementIndex(stop) >= 0;
        Control? first = null;
        var firstIndex = int.MaxValue;
        var isReordered = false;
        foreach (var child in Children)
        {
            var index = GetElementIndex(child);
            if (index < 0)
            {
                continue;
            }

            if (AutomationProperties.GetPositionInSet(child) != index + 1)
            {
                AutomationProperties.SetPositionInSet(child, index + 1);
                isReordered = true;
            }

            AutomationProperties.SetSizeOfSet(child, _tiles?.Count ?? 0);
            if (!hasTabStop && index < firstIndex && GetBounds(index).Top >= viewTop - 1)
            {
                (first, firstIndex) = (child, index);
            }
        }

        if (!hasTabStop)
        {
            KeyboardNavigation.SetTabOnceActiveElement(this, first);
        }

        if (isReordered)
        {
            (ControlAutomationPeer.FromElement(this) as Peer)?.Reorder();
        }

        return size;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);

        if (args.Property == ItemsSourceProperty)
        {
            Follow(args.NewValue as TileList);
        }
        else if (args.Property == TileSizeProperty)
        {
            var top = GetViewport().Top;
            var first = (int)Math.Ceiling(top / (ActualTileSize.Height + Gap)) * Columns;
            InvalidateMeasure();
            if (top > 0 && Scroller is { } scroller)
            {
                // The first row in view stays the first one, with the tile it began with.
                UpdateLayout();
                scroller.Offset = scroller.Offset.WithY(GetBounds(first).Top);
                UpdateLayout();
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(ItemsSource as TileList);
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);

        // The Tab key comes back to the tile it left.
        if (e.Source is Control tile && GetElementIndex(tile) >= 0)
        {
            KeyboardNavigation.SetTabOnceActiveElement(this, tile);
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || e.KeyModifiers != KeyModifiers.None || _tiles is null || e.Source is not Control tile || GetElementIndex(tile) is not (>= 0 and var index))
        {
            return;
        }

        var last = _tiles.Count - 1;
        var page = Math.Max(1, (int)(GetViewport().Height / (ActualTileSize.Height + Gap))) * Columns;
        int? target = e.Key switch
        {
            Key.Left => index - 1,
            Key.Right => index + 1,
            Key.Up => index - Columns,

            // From above the end of a last row that is not full, to its last tile.
            Key.Down => index / Columns < last / Columns ? Math.Min(index + Columns, last) : index,
            Key.PageUp => Math.Max(index - page, index % Columns),
            Key.PageDown => Math.Min(index + page, last),
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (target is { } next)
        {
            // At the edge the focus stays, instead of wandering off to another part of the page.
            e.Handled = true;
            if (next != index && next >= 0 && next <= last)
            {
                FocusTile(next);
            }
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void Follow(TileList? tiles)
    {
        if (_tiles != tiles)
        {
            _tiles?.Changing -= OnChanging;
            _tiles?.Changed -= OnChanged;
            _tiles = tiles;
            _tiles?.Changing += OnChanging;
            _tiles?.Changed += OnChanged;
        }
    }

    private void OnChanging(object? sender, EventArgs e)
    {
        _focused = null;
        if (IsKeyboardFocusWithin
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control { DataContext: TileViewModel tile } control
            && GetElementIndex(control) is >= 0 and var index)
        {
            // It keeps its focus rectangle, or stays without one.
            var method = ((IPseudoClasses)control.Classes).Contains(":focus-visible") ? NavigationMethod.Directional : NavigationMethod.Unspecified;
            _focused = (tile, index, GetViewport().Intersects(GetBounds(index)), method);
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        if (_focused is not { } focused)
        {
            return;
        }

        _focused = null;
        if (_tiles!.Count == 0)
        {
            Emptied?.Invoke(this, EventArgs.Empty);
            return;
        }

        // The repeater gives the focus of a control that is out of view to any other tile, and scrolls to it.
        var offset = Scroller?.Offset;
        UpdateLayout();

        // The tile's place is taken by the next one when it went away.
        var index = _tiles.IndexOf(focused.Tile.Id);
        FocusTile(index < 0 ? Math.Min(focused.Index, _tiles.Count - 1) : index, focused.Method);

        // When the user had scrolled away from the tile, the page does not jump back to it.
        if (!focused.IsInView && offset is { } before)
        {
            Scroller?.Offset = before;
            UpdateLayout();
        }
    }

    // FluentAvalonia's own lists the tiles from the last to the first.
    private sealed class Peer(TileGrid owner) : ControlAutomationPeer(owner)
    {
        public void Reorder() => InvalidateChildren();

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() =>
        [
            .. owner.Children
                .Select(child => (Child: child, Index: owner.GetElementIndex(child)))
                .Where(item => item.Index >= 0)
                .OrderBy(item => item.Index)
                .Select(item => GetOrCreate(item.Child)),
        ];
    }
}
