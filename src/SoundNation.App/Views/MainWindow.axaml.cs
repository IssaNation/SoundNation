using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels;

namespace SoundNation.App.Views;

internal sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Navigation.SelectedItem = MixerItem;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ActualTransparencyLevelProperty)
        {
            UpdateBackground();
        }
    }

    private void UpdateBackground()
    {
        // Mica shows only through a transparent background. Anywhere Mica is not applied, Avalonia
        // reports another level, and the window falls back to the theme's solid background (which
        // follows light and dark) rather than to a see-through or white one.
        if (ActualTransparencyLevel == WindowTransparencyLevel.Mica)
        {
            Background = Brushes.Transparent;
        }
        else
        {
            ClearValue(BackgroundProperty);
        }
    }

    private void OnNavigationSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && e.SelectedItemContainer?.Tag is AppPage page)
        {
            viewModel.NavigateTo(page);
        }
    }
}
