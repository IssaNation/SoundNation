using Avalonia.Automation;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Library;

namespace SoundNation.App.Editor;

/// <summary>
/// The dialog that changes one sound. For now it only renames it.
/// </summary>
internal static class SoundEditor
{
    /// <summary>
    /// Shows the dialog, and saves what the user changed when they press Save.
    /// </summary>
    /// <param name="services">The app's services.</param>
    /// <param name="id">The sound.</param>
    /// <returns>A task that completes when the dialog is closed.</returns>
    public static async Task ShowAsync(AppServices services, SoundId id)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Session.EditObstacle is { } obstacle)
        {
            services.Notices.Show(obstacle);
            return;
        }

        if (!services.Session.Snapshot.TryGetSound(id, out var sound))
        {
            return;
        }

        var name = new TextBox { Text = sound.Name };
        AutomationProperties.SetName(name, "Name");
        var result = await services.Dialogs.ShowAsync(new()
        {
            Title = "Edit sound",
            Content = name,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = FAContentDialogButton.Primary,
        });
        if (result == FAContentDialogResult.Primary)
        {
            services.Session.TryEdit(library => library.RenameSound(id, name.Text));
        }
    }
}
