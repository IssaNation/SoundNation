using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// Shows a hotkey and lets the user press another one. Its data context is a <see cref="HotkeyBoxViewModel"/>.
/// </summary>
/// <remarks>
/// <para>The keys to choose from come from the hotkey thread, whatever the window does with them. So while the box
/// waits, it takes every key and extra mouse button from the window, before anything in it can act: Tab, Enter,
/// Alt and the rest.</para>
/// <para>The two ways are not in step. The hotkey can be known before the window hears of the key, so the box goes
/// on taking keys for a moment, and until the last one it took has been let go.</para>
/// <para>No hotkey works while a box waits, so it stops as soon as the user turns to anything else.</para>
/// </remarks>
internal sealed partial class HotkeyBox : UserControl
{
    // How long the window may be behind the hotkey thread. The timer runs only once the window has no input waiting.
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(300);

    private readonly DispatcherTimer _delay = new(DispatcherPriority.Background) { Interval = Delay };

    // The keys and buttons whose press the window did not get.
    private readonly HashSet<(Key Key, MouseButton Button)> _taken = [];

    private HotkeyBoxViewModel? _box;

    // Whose keys are taken, from the start until all of them have been let go.
    private Window? _window;
    private bool _isEnterDown;

    public HotkeyBox()
    {
        InitializeComponent();
        _delay.Tick += (_, _) =>
        {
            _delay.Stop();
            LetGoIfDone();
        };

        // Enter presses a button when it goes down and again as it repeats. That would be the first key to choose, so
        // here it counts when it is let go, as Space does.
        SetButton.AddHandler(KeyDownEvent, OnSetKeyDown, RoutingStrategies.Tunnel);
        SetButton.AddHandler(KeyUpEvent, OnSetKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        SetButton.LostFocus += (_, _) =>
        {
            _isEnterDown = false;
            _box?.EndCapture();
        };
    }

    private bool IsCapturing => _box is { IsCapturing: true };

    /// <summary>
    /// Gives the keyboard to the button that asks for a key.
    /// </summary>
    public void FocusButton() => SetButton.Focus(NavigationMethod.Tab);

    /// <inheritdoc/>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // A row of a list can get another hotkey to show.
        Stop();
        _box?.PropertyChanged -= OnBoxPropertyChanged;
        _box = DataContext as HotkeyBoxViewModel;
        _box?.PropertyChanged += OnBoxPropertyChanged;
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Stop();
        base.OnDetachedFromVisualTree(e);
    }

    // The left and the right button go on to work: they are how the user turns to something else.
    private static bool CanBeChosen(MouseButton button) => button is MouseButton.Middle or MouseButton.XButton1 or MouseButton.XButton2;

    private void OnSetClick(object? sender, RoutedEventArgs e) => Toggle();

    private void OnClearClick(object? sender, RoutedEventArgs e)
    {
        // The button is about to be hidden, which would lose the keyboard's place.
        SetButton.Focus();
        _box?.ClearCommand.Execute(null);
    }

    private void OnSetKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _isEnterDown = true;
            e.Handled = true;
        }
    }

    private void OnSetKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _isEnterDown)
        {
            _isEnterDown = false;
            e.Handled = true;
            Toggle();
        }
    }

    private void Toggle()
    {
        if (IsCapturing)
        {
            _box!.EndCapture();
        }
        else if (_box is not null && TopLevel.GetTopLevel(this) is Window window)
        {
            // A screen reader can press the button without going there. Only what has the focus notices losing it.
            if (!window.IsActive)
            {
                window.Activate();
            }

            SetButton.Focus();
            if (!window.IsActive || !SetButton.IsFocused)
            {
                return;
            }

            TakeKeys(window);
            _box.BeginCapture();
            if (!IsCapturing)
            {
                LetGo();
            }
        }
    }

    private void Stop()
    {
        _box?.EndCapture();
        LetGo();
    }

    private void TakeKeys(Window window)
    {
        LetGo();
        _window = window;
        window.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(PointerReleasedEvent, OnWindowPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.Deactivated += OnWindowGone;
        window.PropertyChanged += OnWindowPropertyChanged;
        EffectiveViewportChanged += OnViewportChanged;
    }

    private void LetGo()
    {
        _delay.Stop();
        _taken.Clear();
        if (_window is { } window)
        {
            _window = null;
            window.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
            window.RemoveHandler(KeyUpEvent, OnWindowKeyUp);
            window.RemoveHandler(PointerPressedEvent, OnWindowPointerPressed);
            window.RemoveHandler(PointerReleasedEvent, OnWindowPointerReleased);
            window.Deactivated -= OnWindowGone;
            window.PropertyChanged -= OnWindowPropertyChanged;
            EffectiveViewportChanged -= OnViewportChanged;
        }
    }

    private void LetGoIfDone()
    {
        if (!IsCapturing && _taken.Count == 0)
        {
            LetGo();
        }
    }

    private void OnBoxPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HotkeyBoxViewModel.IsCapturing) && !IsCapturing && _window is not null)
        {
            _delay.Start();
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled |= Take((e.Key, MouseButton.None));
        if (IsCapturing && e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            _box!.EndCapture();
        }
    }

    private void OnWindowKeyUp(object? sender, KeyEventArgs e) => e.Handled |= Release((e.Key, MouseButton.None));

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var button = e.GetCurrentPoint(this).Properties.PointerUpdateKind.GetMouseButton();
        if (CanBeChosen(button))
        {
            e.Handled |= Take((Key.None, button));
        }
        else if ((e.Source as Visual)?.GetSelfAndVisualAncestors().Contains(this) != true)
        {
            _box?.EndCapture();
        }
    }

    private void OnWindowPointerReleased(object? sender, PointerReleasedEventArgs e) =>
        e.Handled |= CanBeChosen(e.InitialPressMouseButton) && Release((Key.None, e.InitialPressMouseButton));

    // The window may hear of the key that was chosen only now. After a cancel, any other key is meant for the window.
    // Once the window had time to hear of the last key, only that key is still taken, as it repeats. A key whose
    // release got lost then costs nothing but itself.
    private bool Take((Key Key, MouseButton Button) input)
    {
        if (IsCapturing || (_delay.IsEnabled && _box is { HasCaptured: true }))
        {
            _taken.Add(input);
        }

        return _taken.Contains(input);
    }

    private bool Release((Key Key, MouseButton Button) input)
    {
        var isTaken = _taken.Remove(input);
        if (isTaken)
        {
            LetGoIfDone();
        }

        return isTaken || IsCapturing;
    }

    // Keys that are let go while another window has them never come here.
    private void OnWindowGone(object? sender, EventArgs e) => Stop();

    // Scrolled away, the box still has the focus, but the user no longer sees that it waits for a key.
    private void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (!e.EffectiveViewport.Intersects(new(Bounds.Size)))
        {
            _box?.EndCapture();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_window is { IsVisible: false } or { WindowState: WindowState.Minimized })
        {
            Stop();
        }
    }
}
