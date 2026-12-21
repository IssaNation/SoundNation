using Avalonia;

namespace SoundNation.App;

/// <summary>
/// Brings the main window to the front when another copy of the app is started, including when
/// the window is hidden in the tray or was never opened (<c>--minimized</c>).
/// </summary>
internal static class MainWindowActivator
{
    public static void Activate()
    {
        if (Application.Current is App { WindowHost: { } host })
        {
            host.Show();
        }
    }
}
