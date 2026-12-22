using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using FluentAvalonia.Styling;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Hotkeys;
using SoundNation.App.Services;
using SoundNation.Core.Localization;

namespace SoundNation.App.Soundboard;

/// <summary>
/// One sound on the soundboard: a button that plays it. Its data context is a <see cref="TileViewModel"/>.
/// </summary>
/// <remarks>
/// It draws the card, the colour mark and the progress itself, so a tile that plays redraws one small thing,
/// and only when the bar grew by a visible step.
/// </remarks>
[TemplatePart(ArtPart, typeof(SoundArt))]
[TemplatePart(NamePart, typeof(TextBlock))]
[TemplatePart(StatusPart, typeof(Decorator))]
[TemplatePart(StarPart, typeof(Button))]
[TemplatePart(HotkeyPart, typeof(TextBlock))]
[PseudoClasses(BrokenClass, DraggedClass, FavoriteClass, HotkeyClass)]
internal sealed class SoundTile : Button
{
    public static readonly StyledProperty<SoundPictures?> PicturesProperty = SoundArt.PicturesProperty.AddOwner<SoundTile>();

    public static readonly StyledProperty<ICommand?> FavoriteCommandProperty = AvaloniaProperty.Register<SoundTile, ICommand?>(nameof(FavoriteCommand));

    public static readonly StyledProperty<string?> EditObstacleProperty = AvaloniaProperty.Register<SoundTile, string?>(nameof(EditObstacle));

    private const string ArtPart = "PART_Art";
    private const string NamePart = "PART_Name";
    private const string StatusPart = "PART_Status";
    private const string StarPart = "PART_Star";
    private const string HotkeyPart = "PART_Hotkey";
    private const string BrokenClass = ":broken";
    private const string DraggedClass = ":dragged";
    private const string FavoriteClass = ":favorite";
    private const string HotkeyClass = ":hotkey";

    private const double Corner = 8;
    private const double MarkWidth = 26;
    private const double BarHeight = 4;
    private const double BarInset = 14;
    private const double BarBottom = 8;

    // The room above the art, and under it for the name in two lines and the mark.
    private const double AroundArt = 74;

    // Below this width the name is a little smaller, so that two lines of it still say something.
    private const double SmallWidth = 150;

    // One look for each colour, because brushes and pens cost more than drawing with them.
    private static readonly Dictionary<Color, CardLook> Looks = [];

    private TileViewModel? _tile;
    private SoundArt? _art;
    private TextBlock? _name;
    private Decorator? _status;
    private Button? _star;
    private TextBlock? _hotkey;
    private bool _isAttached;
    private int _step;

    static SoundTile() => AffectsRender<SoundTile>(IsPointerOverProperty, IsPressedProperty);

    /// <summary>Gets or sets where pictures come from.</summary>
    public SoundPictures? Pictures
    {
        get => GetValue(PicturesProperty);
        set => SetValue(PicturesProperty, value);
    }

    /// <summary>Gets or sets what the star does. Its parameter is the tile.</summary>
    public ICommand? FavoriteCommand
    {
        get => GetValue(FavoriteCommandProperty);
        set => SetValue(FavoriteCommandProperty, value);
    }

    /// <summary>Gets or sets why the star cannot be pressed, or <see langword="null"/>.</summary>
    public string? EditObstacle
    {
        get => GetValue(EditObstacleProperty);
        set => SetValue(EditObstacleProperty, value);
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_tile is not { } tile || Bounds.Width < 2 * BarInset || Bounds.Height < 2 * BarInset)
        {
            return;
        }

        var color = FindColor(SoundArt.BrushKeyOf(tile.Sound));
        var accent = FindColor("SoundboardAccentBrush");
        var hasContrast = ActualThemeVariant == FluentAvaloniaTheme.HighContrastTheme;
        var look = LookOf(tile.IsActive ? accent : color);
        var pen = tile.IsActive ? look.ActiveStroke : hasContrast ? look.SolidStroke : look.Stroke;
        var card = new RoundedRect(new Rect(Bounds.Size).Deflate(pen.Thickness / 2), Corner - (pen.Thickness / 2));
        context.DrawRectangle(FindBrush("CardBackgroundFillColorDefaultBrush"), null, card);
        context.DrawRectangle(hasContrast ? null : tile.IsActive ? look.ActiveFill : look.Fill, pen, card);
        if (IsPressed || IsPointerOver)
        {
            context.DrawRectangle(FindBrush(IsPressed ? "SubtleFillColorTertiaryBrush" : "SubtleFillColorSecondaryBrush"), null, card);
        }

        var bar = new Rect(BarInset, Bounds.Height - BarBottom - BarHeight, Bounds.Width - (2 * BarInset), BarHeight);
        if (!tile.IsActive)
        {
            context.DrawRectangle(look.Solid, null, new((Bounds.Width - MarkWidth) / 2, bar.Y + 0.5, MarkWidth, 3), 1.5, 1.5);
            return;
        }

        context.DrawRectangle(FindBrush("MeterTrackBrush"), null, bar, BarHeight / 2, BarHeight / 2);
        if (_step > 0)
        {
            context.DrawRectangle(look.Solid, null, bar.WithWidth(Math.Max(_step, BarHeight)), BarHeight / 2, BarHeight / 2);
        }
    }

    /// <inheritdoc/>
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        _art = e.NameScope.Find<SoundArt>(ArtPart);
        _name = e.NameScope.Find<TextBlock>(NamePart);
        _status = e.NameScope.Find<Decorator>(StatusPart);
        _star = e.NameScope.Find<Button>(StarPart);
        _hotkey = e.NameScope.Find<TextBlock>(HotkeyPart);
        _star?.Click += (_, click) =>
        {
            // The tile below would play.
            click.Handled = true;
            FavoriteCommand?.Execute(_tile);
        };
        ShowSound();
        ShowState();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        // The grid gives every tile the same size, but tells it no height to measure with.
        var size = Parent is TileGrid grid ? grid.ActualTileSize : availableSize;
        _art?.Width = _art.Height = Math.Max(0, size.Height - AroundArt);
        _name?.FontSize = size.Width < SmallWidth ? 13 : 15;
        base.MeasureOverride(size);
        return size;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DataContextProperty)
        {
            Follow(change.NewValue as TileViewModel);
        }
        else if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
        }
        else if (change.Property == BoundsProperty)
        {
            ShowProgress();
        }
        else if (change.Property == EditObstacleProperty)
        {
            ShowStar();
        }
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Follow(DataContext as TileViewModel);
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        // The view model outlives the page.
        _isAttached = false;
        Follow(null);
    }

    private static CardLook LookOf(Color color)
    {
        if (!Looks.TryGetValue(color, out var look))
        {
            Looks[color] = look = new(color);
        }

        return look;
    }

    private void Follow(TileViewModel? tile)
    {
        if (tile == _tile || (tile is not null && !_isAttached))
        {
            return;
        }

        _tile?.PropertyChanged -= OnTilePropertyChanged;
        _tile?.ProgressChanged -= OnTileProgressChanged;
        _tile = tile;
        _tile?.PropertyChanged += OnTilePropertyChanged;
        _tile?.ProgressChanged += OnTileProgressChanged;
        if (_tile is not null)
        {
            ShowSound();
            ShowState();
        }
    }

    private void OnTilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TileViewModel.Sound):
                ShowSound();
                break;
            case nameof(TileViewModel.State):
            case nameof(TileViewModel.IsDragged):
                ShowState();
                break;
        }
    }

    private void OnTileProgressChanged(object? sender, EventArgs e) => ShowProgress();

    private void ShowSound()
    {
        if (_tile is not { } tile)
        {
            return;
        }

        _art?.Sound = tile.Sound;
        _name?.Text = tile.Sound.Name;
        AutomationProperties.SetName(this, tile.Sound.Name);
        AutomationProperties.SetItemStatus(this, tile.Status);
        _hotkey?.Text = HotkeyText.FormatShort(tile.Hotkey);
        PseudoClasses.Set(FavoriteClass, tile.IsFavorite);
        PseudoClasses.Set(HotkeyClass, !tile.Hotkey.IsEmpty);
        ShowHelp();
        ShowStar();
        InvalidateVisual();
    }

    private void ShowState()
    {
        if (_tile is not { } tile)
        {
            return;
        }

        AutomationProperties.SetItemStatus(this, tile.Status);
        var isBroken = IsBroken(tile);
        ShowHelp();
        PseudoClasses.Set(BrokenClass, isBroken);
        PseudoClasses.Set(DraggedClass, tile.IsDragged && Parent is TileGrid);

        // Made when it is needed: hardly any tile ever is.
        _status?.Child = tile.State switch
        {
            TileState.Loading => new FAProgressRing { Width = 18, Height = 18 },
            TileState.Paused => new FASymbolIcon { Symbol = FASymbol.Pause, FontSize = 18 },
            TileState.Listening => new PathIcon { Width = 18, Height = 18, [!PathIcon.DataProperty] = new DynamicResourceExtension("HeadphonesIcon") },
            _ when isBroken => new PathIcon
            {
                Width = 18,
                Height = 18,
                [!PathIcon.DataProperty] = new DynamicResourceExtension("WarningIcon"),
                [!ForegroundProperty] = new DynamicResourceExtension("SystemFillColorCautionBrush"),
            },
            _ => null,
        };
        _status?.Child?.Margin = new(3, 2, 5, 0);
        ShowProgress();
        InvalidateVisual();
    }

    private static bool IsBroken(TileViewModel tile) => tile.State is TileState.Missing or TileState.Damaged or TileState.Unsupported;

    // What a screen reader and the pointer are told beside the name.
    private void ShowHelp()
    {
        if (_tile is not { } tile)
        {
            return;
        }

        var isBroken = IsBroken(tile);
        var hotkey = tile.Hotkey.IsEmpty ? null : Texts.Tile_Hotkey.With(HotkeyText.Format(tile.Hotkey));
        AutomationProperties.SetHelpText(this, (isBroken, hotkey) switch
        {
            (true, null) => Texts.Tile_BrokenHint,
            (true, _) => $"{Texts.Tile_BrokenHint} {hotkey}",
            _ => hotkey,
        });
        var tip = isBroken ? Texts.Tile_NameAndState.With(tile.Sound.Name, tile.Status) : tile.Sound.Name;
        ToolTip.SetTip(this, hotkey is null ? tip : $"{tip}\n{hotkey}");
    }

    private void ShowStar()
    {
        if (_star is not null && _tile is { } tile)
        {
            _star.IsEnabled = EditObstacle is null;
            ToolTip.SetTip(_star, EditObstacle ?? (tile.IsFavorite ? Texts.Tile_RemoveFavorite : Texts.Tile_AddFavorite));
        }
    }

    private void ShowProgress()
    {
        var step = _tile is { IsActive: true } tile ? (int)Math.Round(tile.Progress * Math.Max(0, Bounds.Width - (2 * BarInset))) : 0;
        if (step != _step)
        {
            _step = step;
            InvalidateVisual();
        }
    }

    private IBrush? FindBrush(string key) => this.TryFindResource(key, ActualThemeVariant, out var brush) ? brush as IBrush : null;

    private Color FindColor(string key) => FindBrush(key) is ISolidColorBrush brush ? brush.Color : Colors.Transparent;

    // The shades of the mockup: a little of the colour over a card, more of it at the top.
    private sealed class CardLook(Color color)
    {
        public IImmutableBrush Solid { get; } = new ImmutableSolidColorBrush(color);

        public IImmutableBrush Fill { get; } = Fade(color, 0.1, 0.06);

        public IImmutableBrush ActiveFill { get; } = Fade(color, 0.22, 0.18);

        public ImmutablePen Stroke { get; } = new(new ImmutableSolidColorBrush(color, 0.24), 1);

        public ImmutablePen SolidStroke { get; } = new(new ImmutableSolidColorBrush(color), 1);

        public ImmutablePen ActiveStroke { get; } = new(new ImmutableSolidColorBrush(color), 2);

        private static ImmutableLinearGradientBrush Fade(Color color, double top, double bottom) => new(
            [new(0, WithOpacity(color, top)), new(1, WithOpacity(color, bottom))],
            startPoint: RelativePoint.TopLeft,
            endPoint: new RelativePoint(0, 1, RelativeUnit.Relative));

        private static Color WithOpacity(Color color, double opacity) => new((byte)Math.Round(color.A * opacity), color.R, color.G, color.B);
    }
}
