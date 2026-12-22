using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// How far a sound is: a line that fills, with a mark at its end. It stands where the waveform goes later (M4).
/// </summary>
/// <remarks>It draws only when the mark moves by at least half a pixel. The time beside it says the same in words.</remarks>
internal sealed class PlayerBarProgress : Control
{
    private const double LineHeight = 6;
    private const double MarkHeight = 22;
    private const double MarkWidth = 2;

    private double _drawn;

    /// <summary>
    /// Shows a position.
    /// </summary>
    /// <param name="progress">From 0, nothing, to 1.</param>
    public void Show(double progress)
    {
        if (progress != _drawn && (progress is 0 || Math.Abs(progress - _drawn) * Bounds.Width >= 0.5))
        {
            _drawn = progress;
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        var line = new Rect(0, (height - LineHeight) / 2, width, LineHeight);
        context.DrawRectangle(FindBrush("MeterTrackBrush"), null, line, LineHeight / 2, LineHeight / 2);
        if (_drawn <= 0)
        {
            return;
        }

        // The same as the filled part of the sliders beside it, in contrast themes too.
        var accent = FindBrush("SliderTrackValueFill");
        var end = Math.Max(MarkWidth, width * _drawn);
        context.DrawRectangle(accent, null, line.WithWidth(end), LineHeight / 2, LineHeight / 2);
        context.DrawRectangle(accent, null, new Rect(end - MarkWidth, (height - MarkHeight) / 2, MarkWidth, MarkHeight), 1, 1);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) => new(0, MarkHeight);

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
        }
    }

    private IBrush? FindBrush(string key) => this.TryFindResource(key, ActualThemeVariant, out var brush) ? brush as IBrush : null;
}
