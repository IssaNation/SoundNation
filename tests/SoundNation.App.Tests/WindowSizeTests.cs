using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace SoundNation.App.Tests;

public sealed class WindowSizeTests
{
    [AvaloniaFact]
    public void TheWindowOpensWithTheSizeItWasClosedWith()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        window.Width = 1000;
        window.Height = 700;
        Dispatcher.UIThread.RunJobs();
        window.Close();

        Assert.Equal((1000, 700, false), Saved(app));
        using var next = new TestApp(app.Settings.Current);
        var nextWindow = next.ShowWindow();
        Assert.Equal((1000, 700), (nextWindow.Width, nextWindow.Height));
        nextWindow.Close();
    }

    [AvaloniaFact]
    public void AMaximisedWindowIsMaximisedAgainAndKeepsTheSizeBelowIt()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        window.Width = 1000;
        window.Height = 700;
        Dispatcher.UIThread.RunJobs();
        window.WindowState = WindowState.Maximized;
        Dispatcher.UIThread.RunJobs();
        window.Close();

        Assert.Equal((1000, 700, true), Saved(app));
        using var next = new TestApp(app.Settings.Current);
        var nextWindow = next.ShowWindow();
        Assert.Equal(WindowState.Maximized, nextWindow.WindowState);
        nextWindow.Close();
        Assert.Equal((1000, 700, true), Saved(next));
    }

    [AvaloniaFact]
    public void AWindowClosedWhileMinimisedKeepsHowItWasBefore()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        window.WindowState = WindowState.Maximized;
        Dispatcher.UIThread.RunJobs();
        window.WindowState = WindowState.Minimized;
        Dispatcher.UIThread.RunJobs();
        window.Close();

        Assert.True(app.Settings.Current.Window.Maximized);
    }

    [AvaloniaFact]
    public void AWindowThatOnlyHidesSavesItsSizeToo()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        window.Closing += (_, e) =>
        {
            e.Cancel = !e.IsProgrammatic;
            window.Hide();
        };
        window.Width = 900;
        Dispatcher.UIThread.RunJobs();
        window.Hide();
        window.Close();

        Assert.Equal(900, app.Settings.Current.Window.Width);
    }

    [AvaloniaFact]
    public void TheWindowIsNeverLargerThanTheScreen()
    {
        using var app = new TestApp(TestApp.SetUp with { Window = new() { Width = 9000, Height = 8000 } });

        var window = app.ShowWindow();

        var screen = window.Screens.Primary!;
        Assert.Equal(screen.WorkingArea.Width / screen.Scaling, window.Width);
        Assert.Equal(screen.WorkingArea.Height / screen.Scaling, window.Height);
        window.Close();
    }

    [AvaloniaFact]
    public void SavingTheSizeKeepsWhatElseIsRememberedOfTheWindow()
    {
        var board = Guid.NewGuid().ToString();
        using var app = new TestApp(TestApp.SetUp with { Window = new() { LastBoard = board, TileSize = 200 } });

        app.ShowWindow().Close();

        Assert.Equal(board, app.Settings.Current.Window.LastBoard);
        Assert.Equal(200, app.Settings.Current.Window.TileSize);
    }

    private static (double? Width, double? Height, bool Maximized) Saved(TestApp app)
    {
        var window = app.Settings.Current.Window;
        return (window.Width, window.Height, window.Maximized);
    }
}
