using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace SoundNation.App.Shell;

/// <summary>
/// The notification area (tray) icon. A left click opens the window; the right-click menu has only
/// items that work today: open the window, and quit.
/// </summary>
internal static class AppTrayIcon
{
    public static TrayIcon Create(string productName, WindowIcon icon, MainWindowHost host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentNullException.ThrowIfNull(host);

        var show = new RelayCommand(host.Show);
        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem($"Open {productName}") { Command = show });
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem($"Quit {productName}") { Command = new RelayCommand(host.Quit) });

        return new TrayIcon
        {
            Icon = icon,
            ToolTipText = productName,
            Menu = menu,
            // Runs on a left click (Avalonia's Win32 tray icon raises its click on the left button).
            Command = show,
        };
    }
}
