using Avalonia;
using Avalonia.Controls;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Localization;

namespace SoundNation.App.Views.Pages;

/// <summary>
/// What is different in Windows because of SoundNation, for a dialog.
/// </summary>
internal sealed partial class MixerChanges : UserControl
{
    // The dialog around the list, with its title, its text and its buttons.
    private const double Around = 290;

    public MixerChanges(IReadOnlyList<MixerChangeRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        InitializeComponent();
        AboutText.Text = rows.Count > 0 ? Texts.Mixer_ChangesAbout : Texts.Mixer_ChangesNone;
        Table.IsVisible = rows.Count > 0;
        ChangeList.ItemsSource = rows;
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // So that only the list scrolls, and not the dialog too.
        ChangeList.MaxHeight = Math.Clamp((TopLevel.GetTopLevel(this)?.ClientSize.Height ?? 0) - Around, 120, 400);
    }
}
