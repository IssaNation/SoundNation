using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Editor;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The pages in the window, used as a user would.
/// </summary>
public sealed class PageTests
{
    [AvaloniaFact]
    public async Task TheSoundboardSaysWhyThereAreNoSounds()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        var message = Find<TextBlock>(window, "MessageText");

        Assert.Equal("Opening your sounds...", message.Text);
        await app.StartAsync();
        Assert.Equal("There are no sounds yet.", message.Text);
        await app.AddSoundsAsync("Airhorn");
        Assert.False(message.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingASoundPlaysItAndThePlayerBarNamesIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        await app.AddSoundsAsync("Airhorn", "Crickets");
        var window = app.ShowWindow();
        var nowPlaying = Find<TextBlock>(window, "NowPlayingText");
        Assert.Equal("Nothing", nowPlaying.Text);

        Click(ButtonNamed(window, "Airhorn"));
        app.Services.Poll.Tick();
        Assert.Equal("Airhorn", nowPlaying.Text);

        // The one that started last.
        Click(ButtonNamed(window, "Crickets"));
        app.Services.Poll.Tick();
        Assert.Equal("Crickets", nowPlaying.Text);

        Click(ButtonNamed(window, "Crickets"));
        app.Services.Poll.Tick();
        Assert.Equal("Airhorn", nowPlaying.Text);

        Click(Find<Button>(window, "StopAllButton"));
        app.Services.Poll.Tick();
        Assert.Equal("Nothing", nowPlaying.Text);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ThePlayerBarsSlidersSetWhatEachSideHearsOfTheSounds()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        app.Engine.Meters.Others.Update(0.5f, 480);
        app.Services.Poll.Tick();

        Find<LevelSlider>(window, "MeSlider").Level = 0.3;
        Find<LevelSlider>(window, "OthersSlider").Level = 0.6;

        var sounds = app.Engine.Channels[EngineChannel.Sounds];
        Assert.Equal((0.3f, 0.6f), (sounds.Me, sounds.Others));
        Assert.Equal(0, app.Engine.Channels[EngineChannel.Microphone].Me);
        Assert.Equal(0.5, Find<LevelSlider>(window, "OthersSlider").Peak);
        Assert.Equal(0, Find<LevelSlider>(window, "MeSlider").Peak);
        window.Close();
    }

    [AvaloniaFact]
    public void TheMicrophonePageTurnsItOffAndMutesIt()
    {
        using var app = new TestApp();
        app.Services.Start();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Microphone);
        Dispatcher.UIThread.RunJobs();
        var page = (MicrophonePageViewModel)((MainWindowViewModel)window.DataContext!).CurrentPage;
        Assert.True(app.Engine.IsMicrophoneHeard);

        page.IsMuted = true;
        Assert.True(app.Engine.IsMicrophoneOpen);
        Assert.False(app.Engine.IsMicrophoneHeard);

        page.IsOn = false;
        Assert.False(app.Engine.IsMicrophoneOpen);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("The microphone is off.", page.Status!.Text);

        // The tray menu changes it too, and the page follows.
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        Assert.False(page.IsMuted);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Skip for now", typeof(SoundboardPage))]
    [InlineData("Choose devices", typeof(DevicesPage))]
    public void TheSetupComesFirstAndOpensNoDeviceByItself(string button, Type nextPage)
    {
        using var app = new TestApp(new AppSettings());
        app.Services.Start();
        var window = app.ShowWindow();
        Assert.Single(window.GetVisualDescendants().OfType<SetupPage>());
        Assert.False(app.Engine.IsRunning);

        Click(window.GetVisualDescendants().OfType<Button>().Single(candidate => candidate.Content as string == button));

        Assert.True(app.Settings.Current.Setup.Completed);
        Assert.Single(window.GetVisualDescendants(), visual => visual.GetType() == nextPage);
        Assert.False(app.Engine.WasMicrophoneOpened);
        Assert.All(Enum.GetValues<EndpointRole>(), role => Assert.Equal(EndpointState.Off, app.Services.Audio.GetStatus(role).State));
        window.Close();
    }

    [AvaloniaFact]
    public void TheSettingsPageSavesItsSwitches()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Settings);
        Dispatcher.UIThread.RunJobs();

        foreach (var toggle in window.GetVisualDescendants().OfType<ToggleSwitch>().ToList())
        {
            toggle.IsChecked = true;
        }

        Assert.True(app.Settings.Current.CloseToTray);
        Assert.True(app.Settings.Current.LowImpactMode);
        window.Close();
    }

    [AvaloniaFact]
    public async Task PagesThatAreLeftListenToNothing()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        Assert.True(app.Services.Poll.IsRunning);

        app.Services.NavigateTo(AppPage.Settings);
        app.Services.Poll.Tick();

        Assert.False(app.Services.Poll.IsRunning);
        window.Close();
    }

    [AvaloniaFact]
    public void ANoticeShowsWithItsButtonAndGoesAwayWhenItIsPressed()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        var notice = Find<Border>(window, "Notice");
        Assert.False(notice.IsVisible);
        var pressed = 0;

        app.Services.Notices.Show("Airhorn is ready now.", "Play", () => pressed++);
        Dispatcher.UIThread.RunJobs();
        Assert.True(notice.IsVisible);
        Click(Find<Button>(window, "NoticeAction"));

        Assert.Equal(1, pressed);
        Assert.False(notice.IsVisible);

        // The next one has no button of the last.
        app.Services.Notices.Show("Saved.");
        Assert.Null(app.Services.Notices.ActionText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheEditorRenamesASoundOnSaveOnly()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Dialogs.OnShow = dialog =>
        {
            ((TextBox)dialog.Content!).Text = "Horn";
            return FAContentDialogResult.None;
        };

        await SoundEditor.ShowAsync(app.Services, id);
        Assert.Equal("Airhorn", app.Services.Session.Snapshot.Sounds[0].Name);

        app.Dialogs.OnShow = dialog =>
        {
            ((TextBox)dialog.Content!).Text = "Horn";
            return FAContentDialogResult.Primary;
        };
        await SoundEditor.ShowAsync(app.Services, id);
        Assert.Equal("Horn", app.Services.Session.Snapshot.Sounds[0].Name);
    }

    private static T Find<T>(MainWindow window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static Button ButtonNamed(MainWindow window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => ControlAutomationPeer.CreatePeerForElement(button).GetName() == name);

    private static void Click(Button button)
    {
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }
}
