using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SoundNation.Core.Localization;

namespace SoundNation.App.Controls;

/// <summary>
/// A small question mark that explains what is beside it: while the pointer is on it, and for good after a click or a key. Put
/// <see cref="WithHelp"/> around a title to get one. Anywhere else, set <see cref="Subject"/> too.
/// </summary>
/// <remarks>Only for what somebody may want to know once. What is wrong, or what somebody has to do now, has to be in sight.</remarks>
internal sealed class HelpMark : Button
{
    public static readonly StyledProperty<string?> HelpProperty = AvaloniaProperty.Register<HelpMark, string?>(nameof(Help));

    public static readonly StyledProperty<string?> SubjectProperty = AvaloniaProperty.Register<HelpMark, string?>(nameof(Subject));

    private const double TextWidth = 340;

    private Flyout? _flyout;

    static HelpMark() => HelpProperty.Changed.AddClassHandler<HelpMark>((mark, _) => mark.OnHelpChanged());

    public HelpMark() => IsVisible = false;

    /// <summary>Gets or sets the explanation. Without one there is no mark.</summary>
    public string? Help
    {
        get => GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    /// <summary>Gets or sets the name of what it explains, for a screen reader.</summary>
    public string? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnClick()
    {
        base.OnClick();

        // Otherwise the same words would be there twice.
        ToolTip.SetIsOpen(this, false);
        if (!Close())
        {
            _flyout = new() { Content = Write(), Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Transient };
            _flyout.ShowAt(this);
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // The focus stays here, because there is nothing to do in the explanation.
        if (e?.Key == Key.Escape && Close())
        {
            e.Handled = true;
        }

        base.OnKeyDown(e!);
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Close();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private bool Close()
    {
        if (_flyout is not { IsOpen: true } open)
        {
            return false;
        }

        open.Hide();
        return true;
    }

    private void OnHelpChanged()
    {
        IsVisible = !string.IsNullOrEmpty(Help);
        ToolTip.SetTip(this, IsVisible ? Write() : null);
    }

    private TextBlock Write() => new() { Text = Help, TextWrapping = TextWrapping.Wrap, MaxWidth = TextWidth };

    private sealed class Peer(HelpMark owner) : ButtonAutomationPeer(owner)
    {
        /// <inheritdoc/>
        protected override string? GetNameCore() => Texts.Common_About.With(owner.Subject);

        /// <inheritdoc/>
        protected override string? GetHelpTextCore() => owner.Help;
    }
}
