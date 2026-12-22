using Avalonia;
using Avalonia.Controls;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// The backups on the Settings page.
/// </summary>
internal sealed partial class BackupsCard : UserControl
{
    public BackupsCard() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as BackupsCardViewModel)?.RefreshCommand.Execute(null);
    }
}
