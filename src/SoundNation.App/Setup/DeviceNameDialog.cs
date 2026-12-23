using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Localization;

namespace SoundNation.App.Setup;

/// <summary>
/// Asks for the user's own name for a device. What Windows calls it does not change.
/// </summary>
internal static class DeviceNameDialog
{
    /// <summary>
    /// Shows the dialog, and gives the device the name that the user writes.
    /// </summary>
    /// <param name="services">The app's services.</param>
    /// <param name="id">The device's ID.</param>
    /// <param name="windowsName">What Windows calls it.</param>
    public static async Task ShowAsync(AppServices services, string id, string windowsName)
    {
        ArgumentNullException.ThrowIfNull(services);

        var own = services.DeviceNames.FindOwn(id);
        var box = new TextBox { Text = own, PlaceholderText = windowsName, MaxLength = DeviceNames.MaxLength };
        AutomationProperties.SetName(box, Texts.Common_Name);
        switch (await services.Dialogs.ShowAsync(Create(box, windowsName, hasOwn: own is not null)))
        {
            case FAContentDialogResult.Primary:
                // Whoever writes Windows' name wants it, also if Windows changes it.
                services.DeviceNames.Set(id, box.Text?.Trim() == windowsName ? null : box.Text);
                break;
            case FAContentDialogResult.Secondary:
                services.DeviceNames.Set(id, null);
                break;
        }
    }

    private static FAContentDialog Create(TextBox box, string windowsName, bool hasOwn)
    {
        // Too long for the row of the dialog's own buttons.
        var back = new Button { Content = Texts.DeviceName_UseWindows, IsVisible = hasOwn };
        var dialog = new FAContentDialog
        {
            Title = Texts.DeviceName_Title,
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { box, NewText(Texts.DeviceName_Windows.With(windowsName)), back, NewText(Texts.DeviceName_Hint) },
            },
            PrimaryButtonText = Texts.Common_Save,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        back.Click += (_, _) => dialog.Hide(FAContentDialogResult.Secondary);
        TakeName(dialog, box);
        return dialog;
    }

    private static TextBlock NewText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    /// <summary>
    /// Makes a dialog begin in the field for a name, and close with Enter there if the name can be saved.
    /// </summary>
    internal static void TakeName(FAContentDialog dialog, TextBox box)
    {
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(
            () =>
            {
                box.Focus();
                box.SelectAll();
            },
            DispatcherPriority.Input);

        // The dialog acts when Enter is released, which would also be the Enter that opened it.
        dialog.AddHandler(InputElement.KeyUpEvent, (_, e) => e.Handled |= e.Key == Key.Enter, RoutingStrategies.Tunnel);
        box.KeyDown += (_, e) =>
        {
            if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None })
            {
                e.Handled = true;
                if (dialog.IsPrimaryButtonEnabled)
                {
                    dialog.Hide(FAContentDialogResult.Primary);
                }
            }
        };
    }
}
