using Avalonia;
using Avalonia.Controls;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

internal sealed partial class SettingsPage : UserControl
{
    private Window? _window;

    public SettingsPage() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _window = TopLevel.GetTopLevel(this) as Window;
        _window?.Activated += OnWindowActivated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.Activated -= OnWindowActivated;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    // The user may come back from Windows' settings, where "Start with Windows" can be changed too.
    private void OnWindowActivated(object? sender, EventArgs e) => (DataContext as SettingsPageViewModel)?.Startup.Refresh();
}
