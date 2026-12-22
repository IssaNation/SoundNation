using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.Threading;
using SoundNation.App.Shell;
using SoundNation.App.ViewModels;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

[Collection(PseudoLanguage.Collection)]
public sealed class AppTrayIconTests
{
    [AvaloniaFact]
    public void TheMenuCanBeTranslated()
    {
        using var language = PseudoLanguage.For(PseudoLanguage.Theme);
        using var app = new TestApp();
        var (tray, _) = CreateTray(app);

        Assert.All(
            tray.Menu!.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator),
            item => Assert.Equal("", PseudoLanguage.RemoveTexts(item.Header!)));
    }
    [AvaloniaFact]
    public void TheMenuHasWhatIsNeededWithoutTheWindow()
    {
        using var app = new TestApp();
        var (tray, _) = CreateTray(app);

        var headers = tray.Menu!.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).Select(item => item.Header);

        Assert.Equal(["Open SoundNation", "Open the mixer", "Mute microphone", "Hotkeys", "Stop all sounds", "Quit SoundNation"], headers);
        Assert.Equal("SoundNation", tray.ToolTipText);
        Assert.NotNull(tray.Icon);
    }

    [AvaloniaFact]
    public void ALeftClickOpensTheSmallMixerWithoutTheWindow()
    {
        using var app = new TestApp();
        var (tray, host) = CreateTray(app);

        tray.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(host.Window);
        Assert.True(app.Mixer.IsFollowed);
        tray.Command.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Mixer.IsFollowed);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpenTheMixerShowsTheWindowWithItsPage(bool wasShownBefore)
    {
        // Without the setup, the window begins on another page.
        using var app = new TestApp(new AppSettings());
        var (tray, host) = CreateTray(app);
        if (wasShownBefore)
        {
            host.Show();
            app.Services.NavigateTo(AppPage.Settings);
            host.HideToTray();
        }

        Click(tray, "Open the mixer");

        Assert.True(host.Window!.IsVisible);
        Assert.Equal(AppTrayIcon.MixerPage, ((MainWindowViewModel)host.Window.DataContext!).Page);
        host.Quit();
    }

    [AvaloniaFact]
    public void OpenShowsTheWindowHiddenInTheTray()
    {
        using var app = new TestApp();
        var (tray, host) = CreateTray(app);
        host.Show();
        host.HideToTray();

        Click(tray, "Open SoundNation");

        Assert.True(host.Window!.IsVisible);
        host.Quit();
    }

    [AvaloniaFact]
    public void QuitShutsTheAppDown()
    {
        using var app = new TestApp();
        var (tray, host) = CreateTray(app);
        host.Show();

        Click(tray, "Quit SoundNation");

        Assert.True(host.IsQuitting);
        Assert.Null(host.Window);
    }

    [AvaloniaFact]
    public void MuteMicrophoneMutesAndItsMarkFollowsEveryChange()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var (tray, _) = CreateTray(app);
        var mute = Item(tray, "Mute microphone");
        Assert.True(mute.IsEnabled);
        Assert.False(mute.IsChecked);

        Click(tray, "Mute microphone");
        Assert.True(mute.IsChecked);
        Assert.False(app.Engine.IsMicrophoneHeard);

        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        Assert.False(mute.IsChecked);

        // Off is more silent than muted.
        app.Services.Audio.SetMicrophoneOn(false);
        Assert.False(mute.IsEnabled);
        app.Services.Audio.SetMicrophoneOn(true);
        Assert.True(mute.IsEnabled);
    }

    [AvaloniaFact]
    public void HotkeysTurnsThemOffAndOnAndItsMarkFollows()
    {
        using var app = new TestApp();
        var (tray, _) = CreateTray(app);
        Assert.True(Item(tray, "Hotkeys").IsChecked);

        Click(tray, "Hotkeys");
        Assert.True(app.Services.Hotkeys.IsPaused);
        Assert.False(Item(tray, "Hotkeys").IsChecked);

        app.Services.Hotkeys.IsPaused = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Item(tray, "Hotkeys").IsChecked);
    }

    [AvaloniaFact]
    public async Task StopAllSoundsStopsThem()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Airhorn");
        app.Services.Playback.Play(sounds[0]);
        Assert.Equal(1, app.Engine.ActiveVoiceCount);

        Click(CreateTray(app).Tray, "Stop all sounds");

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    private static NativeMenuItem Item(TrayIcon tray, string header) =>
        tray.Menu!.Items.OfType<NativeMenuItem>().Single(item => item.Header == header);

    // As Windows' menu does it: the item's command and its Click event.
    private static void Click(TrayIcon tray, string header) => ((INativeMenuItemExporterEventsImplBridge)Item(tray, header)).RaiseClicked();

    private static (TrayIcon Tray, MainWindowHost Host) CreateTray(TestApp app)
    {
        MainWindowHost? host = null;
        host = new MainWindowHost(
            () => new MainWindow { DataContext = new MainWindowViewModel(app.Services) },
            () => true,
            () => host!.Window?.Close());
        var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://SoundNation/Assets/SoundNation.ico")));
        return (AppTrayIcon.Create("SoundNation", icon, host, app.Services), host);
    }
}
