using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.ViewModels;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class StatusStripTests
{
    [AvaloniaFact]
    public async Task ThereIsNoStripWhenAllIsWell()
    {
        using var app = new TestApp();
        using var strip = new StatusStripViewModel(app.Services);

        await app.StartAsync();

        Assert.False(strip.IsVisible);
    }

    [AvaloniaFact]
    public void ADeviceProblemShowsWithItsActionAndGoesAwayWithTheProblem()
    {
        using var app = new TestApp();
        app.Engine.Problems[EndpointRole.Others] = EndpointProblem.InUseExclusive;
        app.Services.Audio.Start();
        using var strip = new StatusStripViewModel(app.Services);
        Dispatcher.UIThread.RunJobs();

        Assert.True(strip.IsWarning);
        Assert.Contains("CABLE Input", strip.Text, StringComparison.Ordinal);
        Assert.Equal("Try again", strip.ActionText);
        strip.ActCommand.Execute(null);
        Assert.Contains("Retry Others", app.Engine.Calls);

        app.Engine.SetStatus(new() { Role = EndpointRole.Others, State = EndpointState.Running });
        Dispatcher.UIThread.RunJobs();
        Assert.False(strip.IsVisible);
    }

    [AvaloniaFact]
    public void AMissingHeadsetIsInformationAndAWarningComesFirst()
    {
        using var app = new TestApp();
        app.Engine.Problems[EndpointRole.Me] = EndpointProblem.NotPresent;
        app.Services.Audio.Start();
        using var strip = new StatusStripViewModel(app.Services);
        Dispatcher.UIThread.RunJobs();
        Assert.True(strip.IsVisible);
        Assert.False(strip.IsWarning);

        app.Engine.SetStatus(new() { Role = EndpointRole.Microphone, State = EndpointState.Blocked, Problem = EndpointProblem.AccessDenied });
        Dispatcher.UIThread.RunJobs();
        Assert.True(strip.IsWarning);
        Assert.Equal("Open privacy settings", strip.ActionText);
    }

    [AvaloniaFact]
    public async Task AVoiceChangerThatNeedsTheUserWhileItIsOnIsTold()
    {
        using var app = new TestApp();
        await app.StartAsync();
        using var strip = new StatusStripViewModel(app.Services);
        AppPage? opened = null;
        app.Services.Navigator = page => opened = page;
        foreach (var state in Enum.GetValues<VoiceChangingState>())
        {
            app.Changer.Show(state, isOn: true);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(state is VoiceChangingState.NoEngine or VoiceChangingState.NoVoice or VoiceChangingState.Failed, strip.IsVisible);
        }

        Assert.True(strip.IsWarning);
        Assert.Contains("nobody hears you", strip.Text, StringComparison.Ordinal);
        strip.ActCommand.Execute(null);
        Assert.Equal(AppPage.Microphone, opened);

        // Off, or without the microphone, nobody waits for it.
        app.Services.Audio.SetMicrophoneOn(false);
        Dispatcher.UIThread.RunJobs();
        Assert.False(strip.IsVisible);
        app.Services.Audio.SetMicrophoneOn(true);
        app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.Engine, isOn: false);
        Dispatcher.UIThread.RunJobs();
        Assert.False(strip.IsVisible);
    }

    [AvaloniaFact]
    public void AMessagePutAwayComesBackOnlyAfterItWasGone()
    {
        using var app = new TestApp();
        app.Engine.Problems[EndpointRole.Me] = EndpointProblem.NotPresent;
        app.Services.Audio.Start();
        using var strip = new StatusStripViewModel(app.Services);
        Dispatcher.UIThread.RunJobs();

        strip.DismissCommand.Execute(null);
        Assert.False(strip.IsVisible);
        app.Services.Audio.SetMuted(EngineChannel.Sounds, true);
        Dispatcher.UIThread.RunJobs();
        Assert.False(strip.IsVisible);

        app.Engine.SetStatus(new() { Role = EndpointRole.Me, State = EndpointState.Running, DeviceName = "Headphones" });
        Dispatcher.UIThread.RunJobs();
        app.Engine.SetStatus(new() { Role = EndpointRole.Me, State = EndpointState.Waiting, Problem = EndpointProblem.NotPresent, DeviceName = "Headphones" });
        Dispatcher.UIThread.RunJobs();
        Assert.True(strip.IsVisible);
    }

    [AvaloniaFact]
    public void DevicesThatNobodyChoseAreNoProblem()
    {
        using var app = new TestApp(new() { Setup = new() { Completed = true } });
        app.Services.Audio.Start();
        using var strip = new StatusStripViewModel(app.Services);
        Dispatcher.UIThread.RunJobs();

        Assert.False(strip.IsVisible);
    }

    [AvaloniaFact]
    public void HotkeysThatAreOffAreToldOnlyWhenThereAreAny()
    {
        using var app = new TestApp();
        using var strip = new StatusStripViewModel(app.Services);
        app.Services.Hotkeys.IsPaused = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(strip.IsVisible);

        app.Services.Hotkeys.Set(HotkeyAction.StopAll, HotkeySetting.For(Chord.Parse("F6")));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Hotkeys are off.", "Turn on", false), (strip.Text, strip.ActionText, strip.IsWarning));

        strip.ActCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Services.Hotkeys.IsPaused);
        Assert.False(strip.IsVisible);
    }

    [AvaloniaFact]
    public async Task AReadOnlyLibraryIsTold()
    {
        using var app = new TestApp();
        await using var other = await SoundLibrary.OpenAsync(app.Services.Paths.LibraryDirectory, cancellationToken: TestContext.Current.CancellationToken);
        using var strip = new StatusStripViewModel(app.Services);

        await app.StartAsync();

        Assert.Equal(app.Services.Session.EditObstacle, strip.Text);
    }

    [AvaloniaFact]
    public void SettingsThatCannotBeSavedAreToldAndTriedAgain()
    {
        var store = new InMemorySettingsStore(TestApp.SetUp) { FailWith = new IOException("The disk is full.") };
        using var app = new TestApp(store: store);
        using var strip = new StatusStripViewModel(app.Services);
        app.Settings.Save(settings => settings with { CloseToTray = true });
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("could not be saved", strip.Text, StringComparison.Ordinal);

        store.FailWith = null;
        strip.ActCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(strip.IsVisible);
        Assert.True(store.Stored.CloseToTray);
    }
}
