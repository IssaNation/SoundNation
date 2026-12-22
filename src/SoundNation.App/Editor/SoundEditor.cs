using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;

namespace SoundNation.App.Editor;

/// <summary>
/// The dialog that changes one sound: name, look, boards, how it plays, its hotkey and its trim. It can also delete it.
/// </summary>
internal static class SoundEditor
{
    /// <summary>
    /// Shows the dialog, and saves what the user changed when they press Save.
    /// </summary>
    /// <param name="services">The app's services.</param>
    /// <param name="id">The sound.</param>
    /// <param name="onPlaying">Whether to open it on the tab with the hotkey and all about playing.</param>
    /// <returns>A task that completes when the dialog is closed.</returns>
    public static Task ShowAsync(AppServices services, SoundId id, bool onPlaying = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        return ShowAsync(services, id, onPlaying, services.Dialogs);
    }

    /// <summary>
    /// The same with other dialogs than the app's, for tests in a window.
    /// </summary>
    internal static async Task ShowAsync(AppServices services, SoundId id, bool onPlaying, IDialogs dialogs)
    {
        if (services.Session.EditObstacle is { } obstacle)
        {
            services.Notices.Show(obstacle);
            return;
        }

        if (!services.Session.Snapshot.TryGetSound(id, out var sound))
        {
            return;
        }

        using var viewModel = new SoundEditorViewModel(services, sound) { PageIndex = onPlaying ? SoundEditorViewModel.PlayingPage : 0 };

        // The dialog comes back with everything still in it when the sound is not deleted after all, or when
        // something changed between pressing Save and saving.
        while (true)
        {
            switch (await dialogs.ShowAsync(NewDialog(viewModel)))
            {
                case FAContentDialogResult.Primary when viewModel.TrySave():
                case FAContentDialogResult.Secondary when await TryDeleteAsync(services, id, viewModel.OriginalName, dialogs):
                case FAContentDialogResult.None:
                    return;
            }
        }
    }

    private static FAContentDialog NewDialog(SoundEditorViewModel viewModel)
    {
        var dialog = new FAContentDialog
        {
            Title = Texts.Editor_Title,
            PrimaryButtonText = Texts.Common_Save,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        SoundEditorView view = null!;
        view = new(viewModel, Close);
        dialog.Content = view;
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(view.FocusFirst, DispatcherPriority.Input);
        dialog.PrimaryButtonClick += (_, e) => e.Cancel = !CanSave();

        // The dialog acts when Enter or Escape is released. That would also be the Enter that opened it, or the
        // Escape that closed a list in it. Here both count when they are pressed, and nothing in the dialog took them.
        dialog.AddHandler(InputElement.KeyUpEvent, (_, e) => e.Handled |= e.Key is Key.Enter or Key.Escape, RoutingStrategies.Tunnel);
        dialog.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
                {
                    e.Handled = true;
                    dialog.Hide(FAContentDialogResult.None);
                }
            });
        return dialog;

        void Close(FAContentDialogResult result)
        {
            if (result != FAContentDialogResult.Primary || CanSave())
            {
                dialog.Hide(result);
            }
        }

        bool CanSave()
        {
            if (viewModel.CanSave())
            {
                return true;
            }

            // After the layout has made room for the sentence.
            Dispatcher.UIThread.Post(view.ShowProblem, DispatcherPriority.Background);
            return false;
        }
    }

    // Returns whether the editor is done with, which it also is when the sound was gone already.
    private static async Task<bool> TryDeleteAsync(AppServices services, SoundId id, string name, IDialogs dialogs)
    {
        if (!await dialogs.ConfirmAsync(Texts.Common_DeleteNamed.With(name), Texts.Editor_DeleteText, Texts.Common_Delete))
        {
            return false;
        }

        // What plays of it stops with this.
        if (!services.Session.TryEdit(library => library.RemoveSounds([id])))
        {
            services.Notices.Show(services.Session.EditObstacle!);
        }

        return true;
    }
}
