using Avalonia;
using Avalonia.Controls;

namespace SoundNation.App.Editor;

/// <summary>
/// Shows one of its children at a time and is always as high as the highest of them, so that a dialog keeps its
/// size when the user goes from one tab to the other. Each child is a <see cref="Decorator"/> around the page.
/// </summary>
internal sealed class SteadyPages : Panel
{
    /// <summary>Defines <see cref="SelectedIndex"/>.</summary>
    public static readonly StyledProperty<int> SelectedIndexProperty = AvaloniaProperty.Register<SteadyPages, int>(nameof(SelectedIndex));

    static SteadyPages() => AffectsMeasure<SteadyPages>(SelectedIndexProperty);

    /// <summary>Gets or sets the place of the page that is shown.</summary>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        ShowSelected();
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIndexProperty)
        {
            ShowSelected();
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = default(Size);
        foreach (var child in Children)
        {
            // What is hidden has no size of its own, but what is in it can still be asked.
            var page = child is { IsVisible: false } and Decorator { Child: { } inner } ? inner : child;
            page.Measure(availableSize);
            size = new(Math.Max(size.Width, page.DesiredSize.Width), Math.Max(size.Height, page.DesiredSize.Height));
        }

        // All the width there is, or else a longer sentence in one of them would change it.
        return double.IsFinite(availableSize.Width) ? size.WithWidth(availableSize.Width) : size;
    }

    private void ShowSelected()
    {
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].IsVisible = i == SelectedIndex;
        }
    }
}
