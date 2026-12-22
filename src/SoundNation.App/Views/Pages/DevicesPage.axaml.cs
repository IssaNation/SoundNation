using Avalonia;
using Avalonia.Controls;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

internal sealed partial class DevicesPage : UserControl
{
    private Window? _window;

    public DevicesPage() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        _window?.PropertyChanged += OnWindowPropertyChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.PropertyChanged -= OnWindowPropertyChanged;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        // The test of the cable records. It does not go on behind a window that is hidden or minimised.
        if (_window is { IsVisible: false } or { WindowState: WindowState.Minimized })
        {
            (DataContext as DevicesPageViewModel)?.StopTest();
        }
    }
}
