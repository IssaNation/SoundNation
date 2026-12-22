using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace SoundNation.App.Soundboard;

/// <summary>
/// Puts tabs beside each other. When they need more room than there is, the widest become narrower first;
/// when all are as narrow as they may be, they need more room, and the row scrolls.
/// </summary>
internal sealed class TabPanel : StackPanel
{
    /// <summary>The room there is. A panel in a scroll viewer cannot know it, so <see cref="TabRow"/> tells.</summary>
    public static readonly AttachedProperty<double> RoomProperty =
        AvaloniaProperty.RegisterAttached<TabPanel, Control, double>("Room", double.PositiveInfinity, inherits: true);

    // Enough for the names of the first two tabs.
    private const double LeastWidth = 116;

    static TabPanel() => AffectsMeasure<TabPanel>(RoomProperty);

    public TabPanel() => Orientation = Orientation.Horizontal;

    public static double GetRoom(Control control) => control.GetValue(RoomProperty);

    public static void SetRoom(Control control, double room) => control.SetValue(RoomProperty, room);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var endless = availableSize.WithWidth(double.PositiveInfinity);
        foreach (var child in Children)
        {
            child.Measure(endless);
        }

        var limit = LimitOf([.. Children.Select(child => child.DesiredSize.Width)], GetRoom(this));
        var (width, height) = (0d, 0d);
        foreach (var child in Children)
        {
            if (child.DesiredSize.Width > limit)
            {
                child.Measure(availableSize.WithWidth(limit));
            }

            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new(width, height);
    }

    /// <summary>
    /// Gets the width that no tab may be wider than.
    /// </summary>
    internal static double LimitOf(double[] widths, double room)
    {
        if (widths.Sum() <= room)
        {
            return double.PositiveInfinity;
        }

        // From the narrowest: those below the limit keep their width, and the others share what is left.
        Array.Sort(widths);
        for (var i = 0; i < widths.Length; i++)
        {
            var share = room / (widths.Length - i);
            if (widths[i] > share)
            {
                return Math.Max(LeastWidth, Math.Floor(share));
            }

            room -= widths[i];
        }

        return double.PositiveInfinity;
    }
}
