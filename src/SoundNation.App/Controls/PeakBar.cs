using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SoundNation.App.Services;

namespace SoundNation.App.Controls;

/// <summary>
/// A thin bar that shows how loud something is now. Give it the peak from <see cref="LiveFrame"/>;
/// it draws nothing new while the bar would look the same.
/// </summary>
/// <remarks>
/// The scale is in decibels, from -60 on the left, or at the bottom, to full scale, unless it is told another one.
/// The last 6 dB below full scale have another colour, and the whole bar changes its colour at full scale. It is not
/// in the way of the keyboard, the pointer or a screen reader.
/// </remarks>
internal sealed class PeakBar : Control
{
    public static readonly StyledProperty<double> PeakProperty = AvaloniaProperty.Register<PeakBar, double>(nameof(Peak));

    public static readonly StyledProperty<Orientation> OrientationProperty = AvaloniaProperty.Register<PeakBar, Orientation>(nameof(Orientation));

    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<PeakBar, double>(nameof(Minimum), -60);

    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<PeakBar, double>(nameof(Maximum));

    // From here on, in dBFS, the colour is another one.
    private const double High = -6;

    // In whole steps, so that a level that hardly moves draws nothing.
    private const int Steps = 400;

    private int _step;
    private bool _isClipping;

    static PeakBar()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<PeakBar>(false);
        HeightProperty.OverrideDefaultValue<PeakBar>(3);
    }

    /// <summary>Gets or sets the level: linear, 1 is full scale.</summary>
    public double Peak
    {
        get => GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    /// <summary>Gets or sets which way it goes. One that goes up needs a width, and no height.</summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>Gets or sets the level at which the bar is empty, in dBFS.</summary>
    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    /// <summary>Gets or sets the level at which the bar is full, in dBFS.</summary>
    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>
    /// Gets how much of the bar is filled at a level.
    /// </summary>
    /// <param name="peak">The linear level.</param>
    /// <param name="minimum">The level at which it is empty, in dBFS.</param>
    /// <param name="maximum">The level at which it is full.</param>
    /// <returns>From 0 to 1.</returns>
    internal static double FractionOf(double peak, double minimum = -60, double maximum = 0) =>
        peak > 0 ? Place(20 * Math.Log10(peak), minimum, maximum) : 0;

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        // Drawn as if it went to the right, and turned if it goes up.
        var isUp = Orientation == Orientation.Vertical;
        var size = isUp ? new Size(Bounds.Height, Bounds.Width) : Bounds.Size;
        using var turn = context.PushTransform(isUp ? new Matrix(0, -1, 1, 0, 0, size.Width) : Matrix.Identity);
        var radius = size.Height / 2;
        context.DrawRectangle(FindBrush("MeterTrackBrush"), null, new Rect(size), radius, radius);
        if (_step == 0)
        {
            return;
        }

        var fraction = (double)_step / Steps;
        using var clip = context.PushClip(new RoundedRect(new(size), radius));
        if (_isClipping)
        {
            context.FillRectangle(FindBrush("MeterClippingBrush"), new(0, 0, size.Width * fraction, size.Height));
            return;
        }

        var highFrom = Place(High, Minimum, Maximum);
        context.FillRectangle(FindBrush("MeterSignalBrush"), new(0, 0, size.Width * Math.Min(fraction, highFrom), size.Height));
        if (fraction > highFrom)
        {
            context.FillRectangle(FindBrush("MeterHighBrush"), new(size.Width * highFrom, 0, size.Width * (fraction - highFrom), size.Height));
        }
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PeakProperty || change.Property == MinimumProperty || change.Property == MaximumProperty)
        {
            var step = (int)Math.Round(FractionOf(Peak, Minimum, Maximum) * Steps);
            var isClipping = Peak >= 0.999;
            if (step != _step || isClipping != _isClipping)
            {
                _step = step;
                _isClipping = isClipping;
                InvalidateVisual();
            }
        }
        else if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
        }
    }

    private static double Place(double decibels, double minimum, double maximum) => Math.Clamp((decibels - minimum) / (maximum - minimum), 0, 1);

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var brush) && brush is IBrush found ? found : Brushes.Transparent;
}
