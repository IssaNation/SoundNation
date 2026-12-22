using Avalonia.Controls;
using SoundNation.App.Views;

namespace SoundNation.App.Shell;

/// <summary>
/// Shows, hides and closes the main window, and decides whether closing it quits the app or hides
/// it in the notification area (the close-to-tray setting).
/// </summary>
/// <remarks>
/// The window is created on first use, so an app started with <c>--minimized</c> creates no window
/// until it is opened from the tray. A hidden window draws nothing: Avalonia stops rendering a
/// window while it is hidden.
/// </remarks>
internal sealed class MainWindowHost
{
    private readonly Func<MainWindow> _createWindow;
    private readonly Func<bool> _closeToTray;
    private readonly Action _shutdown;
    private MainWindow? _window;

    /// <param name="createWindow">Creates the window, the first time it is needed and again after it was closed.</param>
    /// <param name="closeToTray">Reads the close-to-tray setting at the moment the window is closed.</param>
    /// <param name="shutdown">Shuts the app down.</param>
    public MainWindowHost(Func<MainWindow> createWindow, Func<bool> closeToTray, Action shutdown)
    {
        ArgumentNullException.ThrowIfNull(createWindow);
        ArgumentNullException.ThrowIfNull(closeToTray);
        ArgumentNullException.ThrowIfNull(shutdown);

        _createWindow = createWindow;
        _closeToTray = closeToTray;
        _shutdown = shutdown;
    }

    /// <summary>
    /// Raised after the window has been hidden in the notification area.
    /// </summary>
    public event EventHandler? HiddenToTray;

    /// <summary>
    /// Raised when the app begins to quit, before the window closes. It can be raised more than once.
    /// </summary>
    public event EventHandler? Quitting;

    /// <summary>
    /// Gets the window, or <see langword="null"/> before it is first needed.
    /// </summary>
    public MainWindow? Window => _window;

    /// <summary>
    /// Gets a value indicating whether the app has started quitting.
    /// </summary>
    public bool IsQuitting { get; private set; }

    public MainWindow GetOrCreateWindow()
    {
        if (_window is null)
        {
            _window = _createWindow();
            _window.Closing += OnClosing;
            _window.Closed += OnClosed;
        }

        return _window;
    }

    /// <summary>
    /// Shows the window and brings it to the front: from the tray icon, or when the app is started again.
    /// </summary>
    public void Show()
    {
        if (IsQuitting)
        {
            return;
        }

        var window = GetOrCreateWindow();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Show();
        window.Activate();
    }

    /// <summary>
    /// Hides the window, leaving only the tray icon. The app keeps running.
    /// </summary>
    public void HideToTray()
    {
        if (_window is not { IsVisible: true } window)
        {
            return;
        }

        window.Hide();
        HiddenToTray?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Quits the app, whatever the close-to-tray setting says.
    /// </summary>
    public void Quit()
    {
        if (IsQuitting)
        {
            return;
        }

        BeginQuit();
        _shutdown();
    }

    /// <summary>
    /// Marks the app as quitting without shutting it down, for a shutdown already under way that did
    /// not start here: one the lifetime started itself, such as Windows signing out. Closing the
    /// window then does not start a second shutdown, and nothing opens the window again.
    /// </summary>
    public void BeginQuit()
    {
        IsQuitting = true;
        Quitting?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Decides whether a request to close the window hides it instead. Only the user's own close
    /// (the close button, Alt+F4, the taskbar) is turned into a hide; quitting the app and Windows
    /// shutting down or signing out always close it.
    /// </summary>
    internal static bool ShouldHideInsteadOfClosing(WindowCloseReason reason, bool closeToTray, bool isQuitting) =>
        closeToTray && !isQuitting && reason == WindowCloseReason.WindowClosing;

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (ShouldHideInsteadOfClosing(e.CloseReason, _closeToTray(), IsQuitting))
        {
            e.Cancel = true;
            HideToTray();
        }
        else
        {
            Quitting?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (sender is MainWindow window)
        {
            window.Closing -= OnClosing;
            window.Closed -= OnClosed;
        }

        _window = null;

        // The window was really closed, not hidden: that quits the app.
        Quit();
    }
}
