using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Shell;
using SoundNation.App.Views;

namespace SoundNation.App.Tests;

// Avalonia's real desktop lifetime, not a fake: the double Exit came from how it shuts down. It
// tracks every window through global handlers, so these tests run alone.
[Collection(Name)]
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DesktopShutdownTests
{
    private const string Name = "Desktop lifetime";

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AShutdownTheLifetimeStartsRaisesExitOnceAndRunsTheTeardownOnce(bool closeToTray)
    {
        // TryShutdown takes the same path as Windows signing out: it closes the window, and the
        // window's Closed handler then quits through the host.
        RunWithLifetime((lifetime, host, counts) =>
        {
            host.Show();
            if (closeToTray)
            {
                host.HideToTray();
            }

            Assert.True(lifetime.TryShutdown());

            Assert.Equal(1, counts.Exits);
            Assert.Equal(1, counts.Teardowns);
            Assert.True(host.IsQuitting);
            Assert.Null(host.Window);
        }, closeToTray);
    }

    [AvaloniaFact]
    public void QuitFromTheTrayRaisesExitOnce()
    {
        RunWithLifetime((_, host, counts) =>
        {
            host.Show();

            host.Quit();

            Assert.Equal(1, counts.Exits);
            Assert.Equal(1, counts.Teardowns);
            Assert.Null(host.Window);
        });
    }

    [AvaloniaFact]
    public void TheTeardownRunsOnceEvenIfExitIsRaisedAgain()
    {
        RunWithLifetime((lifetime, _, counts) =>
        {
            lifetime.Shutdown();
            lifetime.Shutdown();

            Assert.Equal(2, counts.Exits);
            Assert.Equal(1, counts.Teardowns);
        });
    }

    private static void RunWithLifetime(Action<ClassicDesktopStyleApplicationLifetime, MainWindowHost, Counts> test, bool closeToTray = false)
    {
        // Set up as App does: the app quits only through the host.
        using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var counts = new Counts();
        var host = new MainWindowHost(
            () => new MainWindow { DataContext = TestViewModels.MainWindow() },
            () => closeToTray,
            () => lifetime.Shutdown());
        lifetime.Exit += (_, _) => counts.Exits++;
        DesktopShutdown.Attach(lifetime, host, () => counts.Teardowns++);

        // Start runs the lifetime as the app does, with its window tracking, until it shuts down. The
        // test runs inside it; if it does not shut the lifetime down, the forced shutdown here does.
        Exception? failure = null;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                test(lifetime, host, counts);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                if (counts.Exits == 0)
                {
                    lifetime.Shutdown();
                }
            }
        });
        lifetime.Start([]);

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    private sealed class Counts
    {
        public int Exits { get; set; }

        public int Teardowns { get; set; }
    }
}
