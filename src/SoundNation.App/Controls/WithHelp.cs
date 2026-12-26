using Avalonia;
using Avalonia.Controls;

namespace SoundNation.App.Controls;

/// <summary>
/// A title with a <see cref="HelpMark"/> right behind it. The mark stays at the first line of a title that has more, and does not make
/// the line higher.
/// </summary>
internal sealed class WithHelp : Panel
{
    public static readonly StyledProperty<string?> HelpProperty = AvaloniaProperty.Register<WithHelp, string?>(nameof(Help));

    public static readonly StyledProperty<string?> MoreHelpProperty = AvaloniaProperty.Register<WithHelp, string?>(nameof(MoreHelp));

    private const double Gap = 4;

    private readonly HelpMark _mark = new();
    private IDisposable? _subject;

    static WithHelp()
    {
        HelpProperty.Changed.AddClassHandler<WithHelp>((panel, _) => panel.OnHelpChanged());
        MoreHelpProperty.Changed.AddClassHandler<WithHelp>((panel, _) => panel.OnHelpChanged());
    }

    public WithHelp() => Children.Add(_mark);

    /// <summary>Gets or sets the explanation.</summary>
    public string? Help
    {
        get => GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    /// <summary>Gets or sets a second paragraph of it.</summary>
    public string? MoreHelp
    {
        get => GetValue(MoreHelpProperty);
        set => SetValue(MoreHelpProperty, value);
    }

    private TextBlock? Title => Children.OfType<TextBlock>().FirstOrDefault();

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _subject ??= Title is { } title ? _mark.Bind(HelpMark.SubjectProperty, title.GetObservable(TextBlock.TextProperty)) : null;
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        _mark.Measure(Size.Infinity);
        var room = _mark.IsVisible ? _mark.DesiredSize.Width + Gap : 0;
        if (Title is not { } title)
        {
            return new(room, _mark.DesiredSize.Height);
        }

        title.Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - room)));
        return title.DesiredSize.WithWidth(title.DesiredSize.Width + room);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Title is { } title)
        {
            var size = title.DesiredSize;
            title.Arrange(new(0, 0, size.Width, finalSize.Height));
            var line = title.TextLayout.TextLines is [var first, ..] ? first.Height : size.Height;

            // One line can be in the middle of more room than it needs.
            var top = title.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Center ? (finalSize.Height - size.Height) / 2 : 0;
            _mark.Arrange(new(new(size.Width + Gap, top + ((line - _mark.DesiredSize.Height) / 2)), _mark.DesiredSize));
        }

        return finalSize;
    }

    private void OnHelpChanged() =>
        _mark.Help = string.IsNullOrEmpty(MoreHelp) ? Help : $"{Help}{Environment.NewLine}{Environment.NewLine}{MoreHelp}";
}
