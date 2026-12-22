using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

internal sealed partial class SetupPage : UserControl
{
    private SetupPageViewModel? _viewModel;
    private Window? _window;

    public SetupPage() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        _viewModel?.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = DataContext as SetupPageViewModel;
        _viewModel?.PropertyChanged += OnViewModelPropertyChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Closing the window may only hide it, and then the page stays. A microphone must not stay open behind it.
        _window = TopLevel.GetTopLevel(this) as Window;
        _window?.PropertyChanged += OnWindowPropertyChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.PropertyChanged -= OnWindowPropertyChanged;
        _window = null;
        _viewModel?.StopTests();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && _window is { IsVisible: false })
        {
            _viewModel?.OnWindowHidden();
        }
        else if (e.Property == Window.WindowStateProperty && _window is { WindowState: WindowState.Minimized })
        {
            _viewModel?.StopTests();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SetupPageViewModel.Step))
        {
            // Once the step is on the screen. The title takes the focus rather than a button, so that a second
            // press of Enter does not play a tone or turn the microphone on.
            Dispatcher.UIThread.Post(
                () =>
                {
                    Scroller.Offset = default;
                    TitleText.Focus(NavigationMethod.Unspecified);
                },
                DispatcherPriority.Loaded);
        }
    }
}
