using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using SoundNation.App.Shell;
using SoundNation.App.Views;

namespace SoundNation.App.Tests;

public sealed class AppTrayIconTests
{
    [AvaloniaFact]
    public void TheMenuHasOnlyOpenAndQuit()
    {
        var (tray, _) = CreateTray();

        var items = tray.Menu!.Items;
        var headers = items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).Select(item => item.Header);

        Assert.Equal(["Open SoundNation", "Quit SoundNation"], headers);
        Assert.IsType<NativeMenuItemSeparator>(items[1]);
        Assert.Equal("SoundNation", tray.ToolTipText);
        Assert.NotNull(tray.Icon);
    }

    [AvaloniaFact]
    public void ALeftClickOpensTheWindow()
    {
        var (tray, host) = CreateTray();

        tray.Command!.Execute(null);

        Assert.True(host.Window!.IsVisible);
        host.Quit();
    }

    [AvaloniaFact]
    public void OpenShowsTheWindowHiddenInTheTray()
    {
        var (tray, host) = CreateTray();
        host.Show();
        host.HideToTray();

        Item(tray, "Open SoundNation").Command!.Execute(null);

        Assert.True(host.Window!.IsVisible);
        host.Quit();
    }

    [AvaloniaFact]
    public void QuitShutsTheAppDown()
    {
        var (tray, host) = CreateTray();
        host.Show();

        Item(tray, "Quit SoundNation").Command!.Execute(null);

        Assert.True(host.IsQuitting);
        Assert.Null(host.Window);
    }

    private static NativeMenuItem Item(TrayIcon tray, string header) =>
        tray.Menu!.Items.OfType<NativeMenuItem>().Single(item => item.Header == header);

    private static (TrayIcon Tray, MainWindowHost Host) CreateTray()
    {
        MainWindowHost? host = null;
        host = new MainWindowHost(
            () => new MainWindow { DataContext = TestViewModels.MainWindow() },
            () => true,
            () => host!.Window?.Close());
        var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://SoundNation/Assets/SoundNation.ico")));
        return (AppTrayIcon.Create("SoundNation", icon, host), host);
    }
}
