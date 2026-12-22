using FluentAvalonia.UI.Controls;

namespace SoundNation.App.Services;

/// <summary>
/// What a view model needs from the window: dialogs, and opening something outside the app. Tests use a fake.
/// </summary>
/// <remarks>On the UI thread only.</remarks>
internal interface IDialogs
{
    /// <summary>
    /// Asks a question with two answers.
    /// </summary>
    /// <param name="title">The question.</param>
    /// <param name="text">What it means.</param>
    /// <param name="confirmText">The words for yes, such as "Delete". Cancel is the other button, and the default.</param>
    /// <returns>Whether the user confirmed. <see langword="false"/> also when there is no window.</returns>
    Task<bool> ConfirmAsync(string title, string text, string confirmText);

    /// <summary>
    /// Shows a dialog of the caller's own over the main window. One is shown at a time; a second one waits. While
    /// the window is hidden, it waits for the window.
    /// </summary>
    /// <param name="dialog">The dialog.</param>
    /// <returns>The button that closed it.</returns>
    Task<FAContentDialogResult> ShowAsync(FAContentDialog dialog);

    /// <summary>
    /// Opens an address or a folder with the program Windows has for it.
    /// </summary>
    /// <param name="uri">The address, such as <c>https://...</c>, <c>ms-settings:...</c> or a folder's <c>file:///...</c>.</param>
    /// <returns>Whether Windows took it.</returns>
    Task<bool> OpenAsync(Uri uri);

    /// <summary>
    /// Puts a text on the clipboard.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether Windows took it. Another program can keep the clipboard for itself.</returns>
    Task<bool> CopyTextAsync(string text);
}
