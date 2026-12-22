using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels;

namespace SoundNation.App.Views;

internal sealed partial class MainWindow : Window
{
    // Narrower than this, the navigation shows only its icons.
    private const double NarrowWidth = 900;

    private MainWindowViewModel? _viewModel;

    // The size when the window is not maximised. While it is, Width and Height are those of the screen.
    private Size _normalSize;
    private bool _isMaximized;

    public MainWindow() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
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
