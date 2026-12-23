using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.Core.Localization;

namespace SoundNation.App.Profiles;

/// <summary>
/// The content of the dialog to choose a program for a profile.
/// </summary>
internal sealed partial class ProgramPicker : StackPanel
{
    private readonly ProgramPickerViewModel _viewModel;

    public ProgramPicker(ProgramPickerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
    }

    /// <summary>
    /// Makes the dialog. Its result is <see cref="FAContentDialogResult.Primary"/> for the chosen program, and
    /// <see cref="FAContentDialogResult.Secondary"/> for a new profile without one.
    /// </summary>
    public static FAContentDialog CreateDialog(ProgramPickerViewModel viewModel)
    {
        var picker = new ProgramPicker(viewModel);
        var dialog = new FAContentDialog
        {
            Title = viewModel.IsForNew ? Texts.Profiles_New : Texts.Profiles_AddGame,
            Content = picker,
            PrimaryButtonText = viewModel.IsForNew ? Texts.Profiles_Make : Texts.Profiles_Add,
            IsPrimaryButtonEnabled = false,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        viewModel.PropertyChanged += (_, _) => dialog.IsPrimaryButtonEnabled = viewModel.Chosen is not null;
        dialog.Opened += (_, _) =>
        {
            // By itself it would begin at its own first button, which cannot be pressed yet.
            Dispatcher.UIThread.Post(() => picker.FileButton.Focus(), DispatcherPriority.Input);
            _ = picker.FindAsync();
        };
        picker.NoGameButton.Click += (_, _) => dialog.Hide(FAContentDialogResult.Secondary);

        // The dialog acts when Enter is released, which would also be the Enter that opened it.
        dialog.AddHandler(KeyUpEvent, (_, e) => e.Handled |= e.Key == Key.Enter, RoutingStrategies.Tunnel);
        picker.ProgramList.AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None })
                {
                    e.Handled = Confirm(e.Source);
                }
            },
            RoutingStrategies.Tunnel);
        picker.ProgramList.DoubleTapped += (_, e) => Confirm(e.Source);
        return dialog;

        // Enter on a program that is not chosen yet chooses it, and the next one takes it.
        bool Confirm(object? source)
        {
            if (viewModel.Chosen is not { } chosen || (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext != chosen)
            {
                return false;
            }

            dialog.Hide(FAContentDialogResult.Primary);
            return true;
        }
    }

    private async Task FindAsync()
    {
        await _viewModel.FindAsync();

        // The list is the first thing to go to, unless the user has gone somewhere else already.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (FileButton.IsFocused && _viewModel.Chosen is null)
                {
                    ProgramList.ContainerFromIndex(0)?.Focus();
                }
            },
            DispatcherPriority.Background);
    }

    private async void OnFileClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
        {
            return;
        }

        string? path;
        try
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = Texts.Profiles_ChooseFileTitle,
                FileTypeFilter = [new(Texts.Profiles_ProgramFiles) { Patterns = ["*.exe"] }],
            });
            path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
        catch (COMException)
        {
            _viewModel.Problem = Texts.Editor_PickerFailed;
            return;
        }

        if (path is not null)
        {
            await _viewModel.UseFileAsync(path);
        }
    }
}
