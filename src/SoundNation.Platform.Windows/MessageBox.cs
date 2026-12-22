namespace SoundNation.Platform.Windows;

/// <summary>
/// A plain message box of Windows, for the moments when the program has no window of its own.
/// </summary>
public static class MessageBox
{
    private const uint IconInformation = 0x40;
    private const uint SetForeground = 0x10000;

    /// <summary>
    /// Shows a message with an OK button and waits until the user closes it.
    /// </summary>
    /// <param name="title">The title, normally the product name.</param>
    /// <param name="text">The message.</param>
    public static void Show(string title, string text) => _ = NativeMethods.MessageBoxW(0, text, title, IconInformation | SetForeground);
}
