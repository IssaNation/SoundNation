using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace SoundNation.App.Shell;

/// <summary>
/// Where the small windows go that belong to no other window.
/// </summary>
internal static class Placement
{
    // To the edges of the screen, before its scaling.
    private const double Margin = 12;
    private const double IndicatorMargin = 48;

    /// <summary>
    /// Finds the screen at a point, or the main one.
    /// </summary>
    public static Screen? FindScreen(Screens screens, (int X, int Y)? point)
    {
        ArgumentNullException.ThrowIfNull(screens);
        return (point is var (x, y) ? screens.ScreenFromPoint(new PixelPoint(x, y)) : null) ?? screens.Primary ?? (screens.All.Count > 0 ? screens.All[0] : null);
    }

    /// <summary>
    /// Finds the place of a window as near to a point as it can be with all of it in the working area.
    /// </summary>
    /// <param name="area">The working area.</param>
    /// <param name="scaling">The screen's scaling.</param>
    /// <param name="size">The window's size, before scaling.</param>
    /// <param name="point">The point, which goes to the middle of the window's lower edge.</param>
    public static PixelPoint Near(PixelRect area, double scaling, Size size, PixelPoint point)
    {
        var pixels = PixelSize.FromSize(size, scaling);
        var margin = (int)(Margin * scaling);
        return new(
            Limit(point.X - (pixels.Width / 2), area.X + margin, area.Right - margin - pixels.Width),
            Limit(point.Y - pixels.Height, area.Y + margin, area.Bottom - margin - pixels.Height));
    }

    /// <summary>
    /// Gets the most height that a window can have, before scaling.
    /// </summary>
    /// <param name="area">The working area.</param>
    /// <param name="scaling">The screen's scaling.</param>
    public static double MaxHeight(PixelRect area, double scaling) => Math.Max((area.Height / scaling) - (2 * Margin), 1);

    /// <summary>
    /// Finds the place of the indicator: in the middle, near the bottom.
    /// </summary>
    /// <param name="area">The working area.</param>
    /// <param name="scaling">The screen's scaling.</param>
    /// <param name="size">The indicator's size, before scaling.</param>
    public static PixelPoint AtBottom(PixelRect area, double scaling, Size size)
    {
        var pixels = PixelSize.FromSize(size, scaling);
        return new(area.X + ((area.Width - pixels.Width) / 2), area.Bottom - (int)(IndicatorMargin * scaling) - pixels.Height);
    }

    // A window that is larger than the area shows its beginning.
    private static int Limit(int value, int min, int max) => Math.Max(Math.Min(value, max), min);
}
