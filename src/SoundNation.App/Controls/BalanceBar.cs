using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SoundNation.App.Controls;

/// <summary>
/// What is behind the thumb of a slider that rests in the middle: the line, the middle, and the part from there to the
/// thumb.
/// </summary>
internal sealed class BalanceBar : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<BalanceBar, double>(nameof(Value));

    private const double LineHeight = 4;
    private const double MiddleHeight = 14;

    static BalanceBar()
    {
        AffectsRender<BalanceBar>(ValueProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<BalanceBar>(false);
    }

    /// <summary>Gets or sets where the thumb is, from -100 to 100.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        var track = FindBrush("MeterTrackBrush");
        var top = (Bounds.Height - LineHeight) / 2;
        var middle = Bounds.Width / 2;
        context.DrawRectangle(track, null, new Rect(0, top, Bounds.Width, LineHeight), LineHeight / 2, LineHeight / 2);
        context.DrawRectangle(track, null, new Rect(middle - 1, (Bounds.Height - MiddleHeight) / 2, 2, MiddleHeight), 1, 1);
        var way = middle * Math.Clamp(Value, -100, 100) / 100;
        if (way != 0)
        {
            context.FillRectangle(FindBrush("LevelFillBrush"), new(Math.Min(middle, middle + way), top, Math.Abs(way), LineHeight));
        }
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
        }
    }

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var brush) && brush is IBrush found ? found : Brushes.Transparent;
}
