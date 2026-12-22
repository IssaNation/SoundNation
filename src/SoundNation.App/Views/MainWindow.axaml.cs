using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.Platform.Windows.Accessibility;

namespace SoundNation.App.Views;

internal sealed partial class MainWindow : Window
{
    // Narrower than this, the navigation shows only its icons.
    private const double NarrowWidth = 900;

    private MainWindowViewModel? _viewModel;

    // The size when the window is not maximised. While it is, Width and Height are those of the screen.
    private Size _normalSize;
    private bool _isMaximized;

    // What a screen reader was told a moment ago.
    private readonly List<string> _justSaid = [];

    public MainWindow()
    {
        InitializeComponent();
        _ = new FocusKeeper(this);
        AddHandler(LiveText.SaidEvent, OnSaid);
        Notice.PropertyChanged += OnNoticePropertyChanged;
        Notice.KeyDown += OnNoticeKeyDown;
    }

    /// <summary>
    /// F6 goes from one part of the window to the next, as in Windows' own apps, and back with Shift. It is the quick
    /// way to a message before it goes away.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e is { Handled: false, Key: Key.F6, KeyModifiers: KeyModifiers.None or KeyModifiers.Shift }
            && !FocusKeeper.IsCovered(this, e.Source))
        {
            GoToNextPart(e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
            e.Handled = true;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Notices.Said -= OnNoticeSaid;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.Notices.Said += OnNoticeSaid;
            _viewModel.SetTyping(() => IsActive && FocusManager?.GetFocusedElement() is TextBox { IsReadOnly: false });
            RestoreSize(_viewModel);
            SelectPage(_viewModel.Page);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ActualTransparencyLevelProperty)
        {
            UpdateBackground();
        }
        else if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty)
        {
            // Nothing is polled or drawn for a window nobody can see.
            _viewModel?.SetWindowVisible(IsVisible && WindowState != WindowState.Minimized);
            RememberSize();
        }
        else if (change.Property == ClientSizeProperty)
        {
            Navigation?.PaneDisplayMode = ClientSize.Width < NarrowWidth
                ? FANavigationViewPaneDisplayMode.LeftCompact
                : FANavigationViewPaneDisplayMode.Left;

            // Windows reports the size of a maximised window before it says that it is maximised.
            Dispatcher.UIThread.Post(RememberSize);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Also when it is only hidden: the PC may be switched off while the app is in the notification area.
        RememberSize();
        _viewModel?.SaveWindow(_normalSize.Width, _normalSize.Height, _isMaximized);
        base.OnClosing(e);
    }

    private void RestoreSize(MainWindowViewModel viewModel)
    {
        // Never larger than the screen: it may be another one than last time. The window opens in its
        // middle, so it is always within reach.
        var saved = viewModel.WindowSettings;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var available = screen is null
            ? Size.Infinity
            : screen.WorkingArea.Size.ToSize(screen.Scaling);
        Width = Math.Max(Math.Min(saved.Width ?? Width, available.Width), MinWidth);
        Height = Math.Max(Math.Min(saved.Height ?? Height, available.Height), MinHeight);
        _normalSize = new(Width, Height);
        _isMaximized = saved.Maximized;
        if (saved.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void RememberSize()
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            return;
        }

        _isMaximized = WindowState != WindowState.Normal;
        if (!_isMaximized)
        {
            _normalSize = ClientSize;
        }
    }

    private void GoToNextPart(int step)
    {
        // From the page to a notice, which goes away soon. The navigation is around the page, so the page is asked first.
        var page = Navigation.GetVisualDescendants().OfType<UserControl>().FirstOrDefault();
        Visual?[] parts = [page, Notice, StatusStrip, Navigation];
        var current = Array.FindIndex(parts, part => part is InputElement { IsKeyboardFocusWithin: true });
        current = current < 0 && step < 0 ? 0 : current;
        for (var i = 1; i <= parts.Length; i++)
        {
            // In the navigation, to the page that shows.
            if (parts[(current + (step * i) + (parts.Length * 2)) % parts.Length] is { IsEffectivelyVisible: true } part
                && ((part == Navigation && (Navigation.SelectedItem as NavigationItem)?.Focus(NavigationMethod.Tab) == true) || FocusKeeper.FocusFirstIn(part)))
            {
                return;
            }
        }
    }

    private void OnNoticeSaid(object? sender, string text)
    {
        if (IsVisible)
        {
            LiveText.Say(this, text);
        }
    }

    private void OnSaid(object? sender, LiveText.SaidEventArgs e)
    {
        // A page and the status strip can show the same problem, and both say it at once.
        if (_justSaid.Contains(e.Text))
        {
            e.Handled = true;
            return;
        }

        _justSaid.Add(e.Text);
        DispatcherTimer.RunOnce(() => _justSaid.Remove(e.Text), TimeSpan.FromMilliseconds(500));
        if (TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var handle })
        {
            ScreenReader.Say(handle, e.Text);
        }
    }

    // A message stays while the keyboard is in it.
    private void OnNoticePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsKeyboardFocusWithinProperty)
        {
            _viewModel?.Notices.IsHeld = Notice.IsKeyboardFocusWithin;
        }
    }

    private void OnNoticeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            _viewModel?.Notices.Dismiss();
            e.Handled = true;
        }
    }

    private void UpdateBackground()
    {
        // Mica shows only through a background that is not solid. Anywhere Mica is not applied, Avalonia
        // reports another level, and the window falls back to the theme's solid background (which
        // follows light and dark) rather than to a see-through or white one.
        if (ActualTransparencyLevel == WindowTransparencyLevel.Mica)
        {
            Bind(BackgroundProperty, this.GetResourceObservable("MicaTintBrush"));
        }
        else
        {
            ClearValue(BackgroundProperty);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.Page))
        {
            SelectPage(_viewModel!.Page);
        }
    }

    // A page that is not in the navigation, such as the setup, leaves nothing selected.
    private void SelectPage(AppPage page)
    {
        var selected = Navigation.MenuItems
            .Concat(Navigation.FooterMenuItems)
            .OfType<NavigationItem>()
            .FirstOrDefault(item => item.Tag is AppPage tag && tag == page);
        Navigation.SelectedItem = selected;
        Navigation.Classes.Set("NothingSelected", selected is null);
    }

    private void OnNavigationSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (e.SelectedItemContainer?.Tag is AppPage page)
        {
            _viewModel?.NavigateTo(page);
        }
    }
}
