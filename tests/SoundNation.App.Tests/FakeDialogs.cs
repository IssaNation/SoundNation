using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;

namespace SoundNation.App.Tests;

/// <summary>
/// Dialogs that nobody sees: each is written down and answered at once. With a window, they are the real ones over it.
/// </summary>
internal sealed class FakeDialogs : IDialogs
{
    /// <summary>Gets the titles of the questions and dialogs so far.</summary>
    public List<string> Shown { get; } = [];

    /// <summary>Gets what the questions so far said below their titles.</summary>
    public List<string> Questions { get; } = [];

    /// <summary>Gets the addresses that were opened.</summary>
    public List<Uri> Opened { get; } = [];

    /// <summary>Gets the text on the clipboard, which is not the real one.</summary>
    public string? Copied { get; private set; }

    /// <summary>Gets or sets a value indicating whether the clipboard takes text.</summary>
    public bool CanCopy { get; set; } = true;

    /// <summary>Gets or sets the window to show the dialogs in, for a test that uses them itself.</summary>
    public Window? Window { get; set; }

    /// <summary>Gets or sets the answer to every question.</summary>
    public bool Confirms { get; set; }

    /// <summary>Gets or sets what a dialog does before it closes, such as pressing something in it.</summary>
    public Func<FAContentDialog, FAContentDialogResult>? OnShow { get; set; }

    public Task<bool> ConfirmAsync(string title, string text, string confirmText)
    {
        Shown.Add(title);
        Questions.Add(text);
        return Window is null ? Task.FromResult(Confirms) : new WindowDialogs(() => Window).ConfirmAsync(title, text, confirmText);
    }

    public Task<FAContentDialogResult> ShowAsync(FAContentDialog dialog)
    {
        Shown.Add(dialog.Title?.ToString() ?? "");
        return Window is null ? Task.FromResult(OnShow?.Invoke(dialog) ?? FAContentDialogResult.None) : new WindowDialogs(() => Window).ShowAsync(dialog);
    }

    public Task<bool> CopyTextAsync(string text)
    {
        Copied = CanCopy ? text : Copied;
        return Task.FromResult(CanCopy);
    }

    public Task<bool> OpenAsync(Uri uri)
    {
        Opened.Add(uri);
        return Task.FromResult(true);
    }
}
