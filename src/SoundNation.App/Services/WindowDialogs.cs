using Avalonia.Controls;
using FluentAvalonia.UI.Controls;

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
            CloseButtonText = "Cancel",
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

    private async Task<FAContentDialogResult> ShowAfterAsync(Task previous, FAContentDialog dialog)
    {
        await Task.WhenAny(previous);

        // Named, so that it never lands on whichever window happens to be active.
        return window() is { IsVisible: true } owner ? await dialog.ShowAsync(owner) : FAContentDialogResult.None;
    }
}
