using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Shell;
using SoundNation.App.Views;

namespace SoundNation.App.Tests;

public sealed class MainWindowHostTests
{
    [AvaloniaFact]
    public void NoWindowIsCreatedUntilItIsFirstShown()
    {
        var (host, counts) = CreateHost(closeToTray: false);

        Assert.Null(host.Window);
        Assert.Equal(0, counts.Created);

        host.Show();

        Assert.NotNull(host.Window);
        Assert.True(host.Window.IsVisible);
        Assert.Equal(1, counts.Created);
        host.Quit();
    }

    [AvaloniaFact]
    public void ClosingTheWindowQuitsByDefault()
    {
        var (host, counts) = CreateHost(closeToTray: false);
        host.Show();
        var window = host.Window!;

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, counts.Shutdowns);
        Assert.True(host.IsQuitting);
        Assert.Null(host.Window);
    }

    [AvaloniaFact]
    public void WithCloseToTrayClosingHidesTheWindowAndKeepsRunning()
    {
        var (host, counts) = CreateHost(closeToTray: true);
        var hidden = 0;
        host.HiddenToTray += (_, _) => hidden++;
        host.Show();
        var window = host.Window!;

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, counts.Shutdowns);
        Assert.False(host.IsQuitting);
        Assert.Same(window, host.Window);
        Assert.False(window.IsVisible);
        Assert.Equal(1, hidden);
        host.Quit();
    }

    [AvaloniaFact]
    public void OpeningFromTheTrayShowsTheSameWindowAgain()
    {
        var (host, counts) = CreateHost(closeToTray: true);
        host.Show();
        var window = host.Window!;
        window.Close();

        host.Show();

        Assert.Same(window, host.Window);
        Assert.True(window.IsVisible);
        Assert.Equal(1, counts.Created);
        host.Quit();
    }

    [AvaloniaFact]
    public void OpeningRestoresAMinimizedWindow()
    {
        var (host, _) = CreateHost(closeToTray: false);
        host.Show();
        host.Window!.WindowState = WindowState.Minimized;

        host.Show();

        Assert.Equal(WindowState.Normal, host.Window.WindowState);
        host.Quit();
    }

    [AvaloniaFact]
    public void CloseToTrayIsReadWhenTheWindowCloses()
    {
        var closeToTray = true;
        var shutdowns = 0;
        var host = new MainWindowHost(
            () => new MainWindow { DataContext = TestViewModels.MainWindow() },
            () => closeToTray,
            () => shutdowns++);
        host.Show();

        host.Window!.Close();
        Assert.Equal(0, shutdowns);

        closeToTray = false;
        host.Show();
        host.Window!.Close();
        Assert.Equal(1, shutdowns);
    }

    [AvaloniaFact]
    public void QuitFromTheTrayQuitsEvenWithCloseToTray()
    {
        var (host, counts) = CreateHost(closeToTray: true);
        host.Show();
        host.HideToTray();

        host.Quit();
        host.Quit();

        Assert.Equal(1, counts.Shutdowns);
        Assert.True(host.IsQuitting);
    }

    [AvaloniaFact]
    public void AfterBeginQuitClosingTheWindowDoesNotShutDownAgain()
    {
        // The lifetime is already shutting down and closes the window itself.
        var (host, counts) = CreateHost(closeToTray: true);
        host.Show();
        var window = host.Window!;

        host.BeginQuit();
        window.Close();
        host.Show();

        Assert.Equal(0, counts.Shutdowns);
        Assert.True(host.IsQuitting);
        Assert.Null(host.Window);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void NothingOpensOnceQuitting()
    {
        var (host, counts) = CreateHost(closeToTray: false);

        host.Quit();
        host.Show();

        Assert.Null(host.Window);
        Assert.Equal(0, counts.Created);
    }

    [Theory]
    [InlineData(WindowCloseReason.WindowClosing, true, false, true)]
    [InlineData(WindowCloseReason.WindowClosing, false, false, false)]
    [InlineData(WindowCloseReason.WindowClosing, true, true, false)]
    [InlineData(WindowCloseReason.ApplicationShutdown, true, false, false)]
    [InlineData(WindowCloseReason.OSShutdown, true, false, false)]
    [InlineData(WindowCloseReason.OwnerWindowClosing, true, false, false)]
    [InlineData(WindowCloseReason.Undefined, true, false, false)]
    public void OnlyTheUsersOwnCloseIsTurnedIntoHiding(WindowCloseReason reason, bool closeToTray, bool isQuitting, bool hides)
    {
        Assert.Equal(hides, MainWindowHost.ShouldHideInsteadOfClosing(reason, closeToTray, isQuitting));
    }

    private static (MainWindowHost Host, Counts Counts) CreateHost(bool closeToTray)
    {
        var counts = new Counts();
        MainWindowHost? host = null;
        host = new MainWindowHost(
            () =>
            {
                counts.Created++;
                return new MainWindow { DataContext = TestViewModels.MainWindow() };
            },
            () => closeToTray,
            () =>
            {
                counts.Shutdowns++;
                // As the desktop lifetime does: shutting down closes the open window.
                host!.Window?.Close();
            });
        return (host, counts);
    }

    private sealed class Counts
    {
        public int Created { get; set; }

        public int Shutdowns { get; set; }
    }
}
