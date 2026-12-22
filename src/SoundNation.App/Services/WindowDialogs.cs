using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.Core.Localization;

namespace SoundNation.App.Services;

/// <summary>
/// Shows dialogs over the main window.
/// </summary>
/// <param name="window">Gets the window, or <see langword="null"/> while there is none.</param>
internal sealed class WindowDialogs(Func<Window?> window) : IDialogs
{
    private Task _last = Task.CompletedTask;

    /// <inheritdoc/>
    public async Task<bool> ConfirmAsync(string title, string text, string confirmText) =>
        await ShowAsync(new()
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            PrimaryButtonText = confirmText,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Close,
        }) == FAContentDialogResult.Primary;

    /// <inheritdoc/>
    public Task<FAContentDialogResult> ShowAsync(FAContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        var shown = ShowAfterAsync(_last, dialog);
        _last = shown;
        return shown;
    }

    /// <inheritdoc/>
    public async Task<bool> OpenAsync(Uri uri) => window() is { } owner && await owner.Launcher.LaunchUriAsync(uri);

    /// <inheritdoc/>
    public async Task<bool> CopyTextAsync(string text)
    {
        if (window()?.Clipboard is not { } clipboard)
        {
            return false;
        }

        try
        {
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception exception) when (exception is ExternalException or TimeoutException)
        {
            return false;
        }
    }

    private async Task<FAContentDialogResult> ShowAfterAsync(Task previous, FAContentDialog dialog)
    {
        await Task.WhenAny(previous);
        if (window() is not { } owner)
        {
            return FAContentDialogResult.None;
        }

        await WaitUntilVisibleAsync(owner);

        // The focus is on a button or a field, and a screen reader says no more than that by itself.
        dialog.Opened += (_, _) =>
        {
            IEnumerable<object?> parts = dialog.Content is Panel panel ? panel.Children : [dialog.Content];
            var texts = parts.OfType<TextBlock>().Where(block => block.IsVisible).Select(block => block.Text);
            LiveText.Say(dialog, string.Join(' ', texts.Prepend(dialog.Title as string)));
        };

        // Named, so that it never lands on whichever window happens to be active.
        return await dialog.ShowAsync(owner);
    }

    // What an import that ended behind a hidden window has to say is still there when the window comes back.
    private static async Task WaitUntilVisibleAsync(Window owner)
    {
        while (!owner.IsVisible)
        {
            var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            owner.PropertyChanged += OnChanged;
            await shown.Task;
            owner.PropertyChanged -= OnChanged;

            void OnChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Visual.IsVisibleProperty)
                {
                    shown.TrySetResult();
                }
            }
        }
    }
}
