using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SoundNation.Platform.Windows;

namespace SoundNation.App.Shell;

/// <summary>
/// The small bar that shows for a moment what a hotkey changed, over the game. It never gets the focus and lets clicks
/// through; see <see cref="PassiveWindow"/>.
/// </summary>
internal sealed partial class IndicatorWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    // The middle of the screen it is on, as a point that is on that screen for sure.
    private (int X, int Y)? _screen;

    public IndicatorWindow()
    {
        InitializeComponent();

        // Avalonia sets all styles anew whenever one of its own changes, and asks this each time.
        Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | PassiveWindow.ExtendedStyles));
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Hide();
        };
    }

    /// <summary>Gets or sets how long it stays after the last change.</summary>
    internal TimeSpan Duration
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    /// <summary>
    /// Shows a change, on the screen with the window that is in front. One that is still shown takes the new content.
    /// </summary>
    /// <param name="content">The change.</param>
    public void Show(IndicatorContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        DataContext = content;
        Bar.ColumnDefinitions =
        [
            new(content.From, GridUnitType.Star),
            new(content.To - content.From, GridUnitType.Star),
            new(1 - content.To, GridUnitType.Star),
        ];

        _screen = DesktopPoint.OfForegroundScreen();
        Place();
        Show();
        if (TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var handle })
        {
            PassiveWindow.Raise(handle);
        }

        _timer.Stop();
        _timer.Start();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The size is known only once Show has laid it out, which is before it can be seen.
        if (change.Property == ClientSizeProperty)
        {
            Place();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }

    private void Place()
    {
        if (Placement.FindScreen(Screens, _screen) is { } screen)
        {
            Position = Placement.AtBottom(screen.WorkingArea, screen.Scaling, ClientSize);
        }
    }
}
