using Avalonia.Controls.ApplicationLifetimes;

namespace SoundNation.App.Shell;

/// <summary>
/// Connects the window host and the app's teardown to the desktop lifetime, so that every way of
/// quitting runs the teardown once.
/// </summary>
internal static class DesktopShutdown
{
    /// <param name="desktop">The desktop lifetime.</param>
    /// <param name="host">The main window's host.</param>
    /// <param name="teardown">Runs once, when the app exits.</param>
    public static void Attach(IClassicDesktopStyleApplicationLifetime desktop, MainWindowHost host, Action teardown)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(teardown);

        // A shutdown the lifetime starts itself (TryShutdown, or Windows signing out or shutting down)
        // closes the window. The host must know it is quitting before that, or the closed window makes
        // it shut the app down again, inside the first shutdown, and Exit is raised twice.
        desktop.ShutdownRequested += (_, e) =>
        {
            if (!e.Cancel)
            {
                host.BeginQuit();
            }
        };

        // The backstop: the teardown runs once even if Exit is raised again.
        var exited = false;
        desktop.Exit += (_, _) =>
        {
            if (exited)
            {
                return;
            }

            exited = true;
            teardown();
        };
    }
}
