using Avalonia.Controls;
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

    private void OnNavigationSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && e.SelectedItemContainer?.Tag is AppPage page)
        {
            viewModel.NavigateTo(page);
        }
    }
}
