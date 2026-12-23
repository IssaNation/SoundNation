using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using SoundNation.App.Views;
using SoundNation.Platform.Windows;

namespace SoundNation.App.Shell;

/// <summary>
/// The small window that a click on the tray icon opens. It goes away as soon as the user turns to something else, and
/// is only hidden then, for the next time.
/// </summary>
internal sealed partial class FlyoutWindow : Window
{
    // The click on the icon that is to close it takes the focus away first, when the button goes down.
    private static readonly TimeSpan ClickTime = TimeSpan.FromMilliseconds(500);

    private readonly TimeProvider _time;
    private readonly FlyoutViewModel _viewModel;
    private (int X, int Y)? _pointer;
    private long? _leftAt;

    /// <param name="viewModel">What it shows.</param>
    /// <param name="time">The clock.</param>
    public FlyoutWindow(FlyoutViewModel viewModel, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(time);

        _viewModel = viewModel;
        _time = time;
        DataContext = viewModel;
        InitializeComponent();
        Deactivated += (_, _) => Leave();

        // As on the Microphone page: the button shows what is so, whatever it made of the click.
        MuteMicrophoneButton.Click += (_, _) => MuteMicrophoneButton.SetCurrentValue(ToggleButton.IsCheckedProperty, viewModel.IsMicrophoneMuted);
    }

    /// <summary>
    /// Does what a click on the tray icon does: opens it at the mouse pointer, or closes it.
    /// </summary>
    public void Toggle()
    {
        var closedByThisClick = _leftAt is { } leftAt && _time.GetElapsedTime(leftAt) < ClickTime;
        _leftAt = null;
        if (IsVisible)
        {
            Hide();
        }
        else if (!closedByThisClick)
        {
            Open();
        }
    }

    /// <summary>
    /// Closes it because the user has turned to something else.
    /// </summary>
    internal void Leave()
    {
        if (IsVisible)
        {
            _leftAt = _time.GetTimestamp();
            Hide();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e is { Handled: false, Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            e.Handled = true;
            Hide();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ClientSizeProperty)
        {
            // Also before it can be seen: its height is known only once Show has laid it out.
            Place();
        }
        else if (change.Property == IsVisibleProperty && !IsVisible)
        {
            _viewModel.Close();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Alt+F4. The app closes it for good when it quits.
        if (e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    private void Open()
    {
        _pointer = DesktopPoint.OfPointer();
        _viewModel.Open();
        Place();
        Show();
        Activate();
        FocusKeeper.FocusFirstIn(Channels, NavigationMethod.Unspecified);
    }

    private void Place()
    {
        if (Placement.FindScreen(Screens, _pointer) is not { } screen)
        {
            return;
        }

        MaxHeight = Placement.MaxHeight(screen.WorkingArea, screen.Scaling);
        var (x, y) = _pointer ?? (screen.WorkingArea.Right, screen.WorkingArea.Bottom);
        Position = Placement.Near(screen.WorkingArea, screen.Scaling, ClientSize, new(x, y));
    }
}
