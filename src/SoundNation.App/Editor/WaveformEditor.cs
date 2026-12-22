using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SoundNation.Audio;
using SoundNation.Core.Localization;

namespace SoundNation.App.Editor;

/// <summary>
/// The picture of a sound, with a handle at the start and the end of the part that plays, and its fades. All four can be
/// dragged. The keyboard has the two handles, and the fields below the picture for the fades.
/// </summary>
internal sealed class WaveformEditor : Control
{
    public static readonly StyledProperty<TrimViewModel?> TrimProperty = AvaloniaProperty.Register<WaveformEditor, TrimViewModel?>(nameof(Trim));

    /// <summary>The key of the brush for the part that plays. FluentAvalonia's accent brush cannot be seen in contrast themes.</summary>
    internal const string PartBrush = "SoundBlueBrush";

    /// <summary>The key of the brush behind it all.</summary>
    internal const string BackBrush = "LayerFillColorDefaultBrush";

    // Room beside the wave for a handle at its end, and above and below it.
    private const double Side = TrimHandle.Thickness + 2;
    private const double Gap = 10;

    // Where the sound is cut, on the side that is cut off.
    private const double Line = 2;

    private const double KnobRadius = 5.5;

    // How far from the middle of a knob, and from the inner side of a handle, the pointer still takes it.
    private const double KnobReach = 11;
    private const double HandleReach = 6;

    private const double Dimmed = 0.5;

    private readonly TrimHandle _start = new(isEnd: false);
    private readonly TrimHandle _end = new(isEnd: true);
    private (double Start, double End) _before;

    // The wave as it was drawn last, and what it was made of.
    private Geometry? _wave;
    private (IReadOnlyList<SamplePeak> Peaks, Rect Area) _drawn;

    private Part _dragged;

    // How far the pointer is from the middle of what it drags.
    private double _grabbed;

    public WaveformEditor()
    {
        AutomationProperties.SetName(_start, Texts.Trim_Start);
        AutomationProperties.SetName(_end, Texts.Trim_End);
        LogicalChildren.AddRange([_start, _end]);
        VisualChildren.AddRange([_start, _end]);
    }

    private enum Part
    {
        None,
        Start,
        End,
        FadeIn,
        FadeOut,
    }

    /// <summary>Gets or sets what this shows and changes.</summary>
    public TrimViewModel? Trim
    {
        get => GetValue(TrimProperty);
        set => SetValue(TrimProperty, value);
    }

    private Rect Area => new Rect(Bounds.Size).Deflate(new Thickness(Side, Gap));

    /// <summary>
    /// Gets a brush of the theme that a control has now. As a copy, because one from the contrast theme takes its colour
    /// from another resource, and drawing with it directly can show the colour it had before.
    /// </summary>
    internal static IBrush FindBrush(Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var brush) && brush is IBrush found ? found.ToImmutable() : Brushes.Transparent;

    /// <summary>
    /// Gets where the pointer takes something, for tests.
    /// </summary>
    /// <param name="seconds">The time.</param>
    /// <param name="isFade">Whether the knob of a fade, not a handle.</param>
    internal Point PlaceOf(double seconds, bool isFade) => new(ToX(seconds), isFade ? Area.Top : Area.Center.Y);

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(
            FindBrush(this, BackBrush),
            new Pen(FindBrush(this, "CardStrokeColorDefaultBrush")),
            new RoundedRect(bounds.Deflate(0.5), 6));
        if (Trim is not { IsReady: true, Length: > 0 } trim)
        {
            return;
        }

        var area = Area;
        var (start, end) = (ToX(trim.Start), ToX(trim.End));
        var part = new Rect(start, 0, end - start, bounds.Height);
        context.FillRectangle(FindBrush(this, "SubtleFillColorSecondaryBrush"), part.Deflate(new Thickness(0, 1)));

        var wave = WaveOf(trim.Peaks, area);
        using (context.PushOpacity(Dimmed))
        {
            var cut = FindBrush(this, "ControlStrongStrokeColorDefaultBrush");
            using (context.PushClip(new Rect(0, 0, start, bounds.Height)))
            {
                context.DrawGeometry(cut, null, wave);
            }

            using (context.PushClip(new Rect(end, 0, Math.Max(0, bounds.Width - end), bounds.Height)))
            {
                context.DrawGeometry(cut, null, wave);
            }
        }

        var accent = FindBrush(this, PartBrush);
        using (context.PushClip(part))
        {
            context.DrawGeometry(accent, null, wave);
        }

        context.FillRectangle(accent, new(start - Line, 0, Line, bounds.Height));
        context.FillRectangle(accent, new(end, 0, Line, bounds.Height));

        var line = FindBrush(this, "TextFillColorPrimaryBrush");
        var (fadedIn, fadesOut) = (new Point(ToX(trim.Start + trim.FadeIn), area.Top), new Point(ToX(trim.End - trim.FadeOut), area.Top));
        DrawFade(new(start, area.Bottom), fadedIn);
        DrawFade(new(end, area.Bottom), fadesOut);

        if (trim.Playhead is { } playhead)
        {
            context.FillRectangle(line, new(ToX(Math.Min(playhead, trim.Length)) - 1, 0, 2, bounds.Height));
        }

        // The rising line, with what it takes away dimmed, and the knob to drag it by.
        void DrawFade(Point silent, Point full)
        {
            if (full.X != silent.X)
            {
                using (context.PushOpacity(Dimmed))
                {
                    var above = new PolylineGeometry([silent, full, new(full.X, 0), new(silent.X, 0)], isFilled: true);
                    context.DrawGeometry(FindBrush(this, BackBrush), null, above);
                }

                context.DrawLine(new Pen(line, 1.5), silent, full);
            }

            context.DrawEllipse(FindBrush(this, BackBrush), new Pen(line, 2), full, KnobRadius, KnobRadius);
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        // All the room there is; the picture has no size of its own.
        _start.Measure(availableSize);
        _end.Measure(availableSize);
        return default;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = new Size(TrimHandle.Thickness, Math.Max(0, finalSize.Height - TrimHandle.RoomAbove));
        _start.Arrange(new(new(ToX(Trim?.Start ?? 0, finalSize.Width) - TrimHandle.Thickness, TrimHandle.RoomAbove), size));
        _end.Arrange(new(new(ToX(Trim?.End ?? 0, finalSize.Width), TrimHandle.RoomAbove), size));
        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TrimProperty)
        {
            if (change.OldValue is TrimViewModel old)
            {
                old.Changed -= OnTrimChanged;
                old.PropertyChanged -= OnTrimPropertyChanged;
            }

            _start.Trim = _end.Trim = Trim;
            if (Trim is { } trim)
            {
                trim.Changed += OnTrimChanged;
                trim.PropertyChanged += OnTrimPropertyChanged;
            }

            Refresh();
        }
        else if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
            _start.InvalidateVisual();
            _end.InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (e.Handled || !point.Properties.IsLeftButtonPressed || PartAt(point.Position) is not (not Part.None and var part))
        {
            return;
        }

        e.Handled = true;
        _dragged = part;
        _grabbed = point.Position.X - ToX(TimeOf(part));
        e.Pointer.Capture(this);
        (part switch { Part.Start => _start, Part.End => _end, _ => null })?.Focus();
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_dragged == Part.None || Trim is not { } trim)
        {
            Cursor = PartAt(position) == Part.None ? null : new(StandardCursorType.SizeWestEast);
            return;
        }

        e.Handled = true;
        var seconds = (position.X - _grabbed - Side) / Area.Width * trim.Length;
        switch (_dragged)
        {
            case Part.Start:
                trim.MoveStart(seconds);
                break;
            case Part.End:
                trim.MoveEnd(seconds);
                break;
            case Part.FadeIn:
                trim.SetFadeIn(seconds - trim.Start);
                break;
            default:
                trim.SetFadeOut(trim.End - seconds);
                break;
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragged = Part.None;
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragged = Part.None;
    }

    private double ToX(double seconds) => ToX(seconds, Bounds.Width);

    private double ToX(double seconds, double width) =>
        Side + (Trim is { Length: > 0 } trim ? seconds / trim.Length * Math.Max(0, width - (2 * Side)) : 0);

    private double TimeOf(Part part) => (Trim, part) switch
    {
        ({ } trim, Part.Start) => trim.Start,
        ({ } trim, Part.End) => trim.End,
        ({ } trim, Part.FadeIn) => trim.Start + trim.FadeIn,
        ({ } trim, Part.FadeOut) => trim.End - trim.FadeOut,
        _ => 0,
    };

    // The knobs are at the top, also over a handle. Where two are in the same place, each has its own side.
    private Part PartAt(Point point)
    {
        if (Trim is not { IsReady: true })
        {
            return Part.None;
        }

        if (point.Y <= Area.Top + KnobReach)
        {
            var (fadeIn, fadeOut) = (point.X - ToX(TimeOf(Part.FadeIn)), point.X - ToX(TimeOf(Part.FadeOut)));
            var isFadeIn = Math.Abs(fadeIn) < Math.Abs(fadeOut) || (fadeIn == fadeOut && fadeIn <= 0);
            if (Math.Abs(isFadeIn ? fadeIn : fadeOut) <= KnobReach)
            {
                return isFadeIn ? Part.FadeIn : Part.FadeOut;
            }
        }

        // Positive on the inner side of a handle.
        var (start, end) = (point.X - ToX(TimeOf(Part.Start)), ToX(TimeOf(Part.End)) - point.X);
        var isStart = start < end;
        return (isStart ? start : end) is >= -Side and <= HandleReach ? (isStart ? Part.Start : Part.End) : Part.None;
    }

    private Geometry WaveOf(IReadOnlyList<SamplePeak> peaks, Rect area)
    {
        if (_wave is not null && _drawn == (peaks, area))
        {
            return _wave;
        }

        // As high as there is room, so that a quiet sound can be seen too, but silence stays a line.
        var loudest = peaks.Max(peak => Math.Max(Math.Abs(peak.Min), Math.Abs(peak.Max)));
        var scale = area.Height / 2 / Math.Max(loudest, 0.001);
        var wave = new StreamGeometry();
        using (var draw = wave.Open())
        {
            draw.BeginFigure(new(area.Left, area.Center.Y), isFilled: true);
            for (var i = 0; i < peaks.Count; i++)
            {
                draw.LineTo(new(XOf(i), area.Center.Y - Math.Max(peaks[i].Max * scale, 0.5)));
            }

            draw.LineTo(new(area.Right, area.Center.Y));
            for (var i = peaks.Count - 1; i >= 0; i--)
            {
                draw.LineTo(new(XOf(i), area.Center.Y - Math.Min(peaks[i].Min * scale, -0.5)));
            }

            draw.EndFigure(isClosed: true);
        }

        _drawn = (peaks, area);
        return _wave = wave;

        double XOf(int column) => area.Left + ((column + 0.5) / peaks.Count * area.Width);
    }

    private void Refresh()
    {
        _start.IsVisible = _end.IsVisible = Trim?.IsReady == true;
        InvalidateArrange();
        InvalidateVisual();
        _start.Refresh(_before.Start);
        _end.Refresh(_before.End);
        _before = (_start.Value, _end.Value);
    }

    private void OnTrimChanged(object? sender, EventArgs e) => Refresh();

    private void OnTrimPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrimViewModel.Playhead))
        {
            InvalidateVisual();
        }
        else if (e.PropertyName == nameof(TrimViewModel.IsReady))
        {
            Refresh();
        }
    }
}
