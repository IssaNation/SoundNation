using Avalonia;
using Avalonia.Controls;

namespace SoundNation.App.Soundboard;

/// <summary>
/// The tabs, in a scroll viewer, and right behind the last one the button that adds another.
/// </summary>
internal sealed class TabRow : Panel
{
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var (tabs, button) = (Children[0], Children[1]);
        button.Measure(availableSize);
        var room = Math.Max(0, availableSize.Width - button.DesiredSize.Width);
        TabPanel.SetRoom(tabs, room);
        tabs.Measure(availableSize.WithWidth(room));
        return new(tabs.DesiredSize.Width + button.DesiredSize.Width, Math.Max(tabs.DesiredSize.Height, button.DesiredSize.Height));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (tabs, button) = (Children[0], Children[1]);
        var width = Math.Min(tabs.DesiredSize.Width, Math.Max(0, finalSize.Width - button.DesiredSize.Width));
        tabs.Arrange(new(0, 0, width, finalSize.Height));
        button.Arrange(new(width, 0, button.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }
}
