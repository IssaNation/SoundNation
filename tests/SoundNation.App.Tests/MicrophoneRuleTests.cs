using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The microphone, without exceptions: what the user muted or turned off is silent at once, stays silent, and is
/// silent after the next start, whatever waits, fails or cannot be read.
/// </summary>
public sealed class MicrophoneRuleTests
{
    private const EngineChannel Mic = EngineChannel.Microphone;

    [AvaloniaFact]
    public void TheChannelsAreSetBeforeTheEngineStarts()
    {
        using var app = new TestApp(Muted(TestApp.SetUp));

        app.Services.Audio.Start();

        // A new engine is not muted.
        var calls = app.Engine.Calls.ToList();
        Assert.Contains("Mute Microphone", calls[..calls.IndexOf("Start None")]);
        Assert.False(app.Engine.WasMicrophoneHeard);
    }

    [AvaloniaFact]
    public void TheEngineStartsWithoutTheMicrophoneWhichFollowsAtOnce()
    {
        using var app = new TestApp();

        app.Services.Audio.Start();

        Assert.True(app.Engine.IsMicrophoneHeard);
        Assert.Equal(["Start None", "Configure Microphone"], Configurations(app));
    }

    [AvaloniaFact]
    public void AMicrophoneTurnedOffWhileADeviceStillOpensAtStartIsNeverOpened()
    {
        using var app = new TestApp(TestApp.SetUp with { Audio = TestApp.SetUp.Audio with { VoiceSource = VoiceSourceChoice.None } });
        app.Engine.HoldStart = new();
        app.Services.Audio.Start();

        app.Services.Audio.SetMicrophoneOn(true);
        app.Services.Audio.SetMicrophoneOn(false);
        app.Engine.HoldStart.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.False(app.Engine.IsMicrophoneOpen);
        Assert.Equal(VoiceSource.None, app.Engine.Configuration!.VoiceSource);
    }

    [AvaloniaFact]
    public void AMuteReachesTheEngineAndTheFileAtOnceWhileAConfigurationWaits()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        app.Engine.HoldConfigure = new();
        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Cable);

        app.Services.Audio.SetMuted(Mic, true);

        Assert.True(app.Engine.Channels[Mic].Muted);
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);

        app.Engine.HoldConfigure.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Engine.Channels[Mic].Muted);
    }

    [AvaloniaFact]
    public void OffClosesTheMicrophoneAtOnceWhileAnEarlierConfigurationThatHasItOnWaits()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        app.Engine.HoldConfigure = new();
        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Cable);
        Assert.Equal("Configure Microphone", app.Engine.Calls[^1]);

        app.Services.Audio.SetMicrophoneOn(false);

        Assert.False(app.Engine.IsMicrophoneOpen);
        Assert.Equal(VoiceSourceChoice.None, app.Store.Stored.Audio.EffectiveVoiceSource);

        // Now the engine gets to the one that waited.
        app.Engine.HoldConfigure.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Engine.IsMicrophoneOpen);
        Assert.Equal(TestApp.Cable.Id, app.Engine.Configuration!.Me.DeviceId);
    }

    [AvaloniaFact]
    public void OffWinsOverAnOnThatWasStillWaiting()
    {
        using var app = new TestApp(TestApp.SetUp with { Audio = TestApp.SetUp.Audio with { VoiceSource = VoiceSourceChoice.None } });
        app.Services.Audio.Start();
        app.Engine.HoldConfigure = new();

        app.Services.Audio.SetMicrophoneOn(true);
        app.Services.Audio.SetMicrophoneOn(false);
        app.Engine.HoldConfigure.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.False(app.Engine.WasMicrophoneOpened);
        Assert.False(app.Services.Audio.IsMicrophoneOn);
    }

    [AvaloniaFact]
    public void OnAfterOffTurnsTheMicrophoneOnAgain()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        app.Engine.HoldConfigure = new();
        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Cable);
        app.Services.Audio.SetMicrophoneOn(false);

        app.Services.Audio.SetMicrophoneOn(true);
        app.Engine.HoldConfigure.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public void OnlyTheLatestWishIsConfigured()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        app.Engine.HoldConfigure = new();

        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Cable);
        app.Services.Audio.SelectDevice(EndpointRole.Me, null);
        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Headphones);
        app.Engine.HoldConfigure.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(TestApp.Headphones.Id, app.Engine.Configuration!.Me.DeviceId);
    }

    [AvaloniaFact]
    public void MuteAloneKeepsTheDeviceOpenAndOffClosesIt()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();

        app.Services.Audio.SetMuted(Mic, true);
        Assert.True(app.Engine.IsMicrophoneOpen);

        app.Services.Audio.SetMicrophoneOn(false);
        Assert.False(app.Engine.IsMicrophoneOpen);
    }

    [AvaloniaFact]
    public void ChoosingNoMicrophoneClosesItAtOnce()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        app.Engine.HoldConfigure = new();

        app.Services.Audio.SelectDevice(EndpointRole.Microphone, null);

        Assert.False(app.Engine.IsMicrophoneOpen);
        Assert.Equal(EndpointAction.ChooseDevice, app.Services.Audio.GetAdvice(EndpointRole.Microphone).Action);
    }

    [AvaloniaFact]
    public async Task AMicrophoneThatWaitsForTheVoiceChangerIsNotSaidToBeOff()
    {
        using var app = new TestApp();
        await app.StartAsync();
        app.Settings.Save(settings => settings with { Audio = settings.Audio with { Changer = new() { On = true } } });
        app.Services.Audio.SetMicrophoneOn(true);
        Dispatcher.UIThread.RunJobs();

        // The voice changer has no voice to give yet.
        Assert.Equal(EndpointProblem.VoiceSourceNone, app.Services.Audio.GetStatus(EndpointRole.Microphone).Problem);
        Assert.Equal(new(Texts.Device_MicrophoneWaits, Severity.None), app.Services.Audio.GetAdvice(EndpointRole.Microphone));

        app.Services.Audio.SetMicrophoneOn(false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new(Texts.Device_MicrophoneOff, Severity.None), app.Services.Audio.GetAdvice(EndpointRole.Microphone));
    }

    [AvaloniaFact]
    public void ASliderSavedLaterDoesNotTakeAMuteBack()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        app.Services.Audio.SetLevel(Mic, 0.5);

        // Muted between the movement and its delayed save.
        app.Services.Audio.SetMuted(Mic, true);
        Assert.Null(app.Store.Stored.Audio.Channels.Microphone.Level);
        app.Services.Audio.SaveSliders();

        var saved = app.Store.Stored.Audio.MicrophoneMix;
        Assert.Equal(0.5f, saved.Level);
        Assert.True(saved.Muted);
        Assert.True(app.Engine.Channels[Mic].Muted);
    }

    [AvaloniaFact]
    public async Task ASliderIsHeardAtOnceAndSavedOnceItRests()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var saves = app.Store.Saved.Count;

        for (var level = 0.1; level < 0.6; level += 0.1)
        {
            app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Others, level);
        }

        Assert.Equal(0.5f, app.Engine.Channels[EngineChannel.Sounds].Others, 3);
        Assert.Equal(0.5f, app.Services.Audio.Sounds.Others, 3);
        Assert.Equal(saves, app.Store.Saved.Count);
        await TestApp.WaitUntilAsync(() => app.Store.Saved.Count > saves);
        Assert.Equal(saves + 1, app.Store.Saved.Count);
        Assert.Equal(0.5f, app.Store.Stored.Audio.SoundsMix.Others, 3);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMuteThatCouldNotBeSavedStaysSilentAtTheNextStart(bool off)
    {
        // Every save fails, and the file goes on saying that the microphone is on.
        var store = new InMemorySettingsStore(TestApp.SetUp) { FailWith = new IOException("The disk is full.") };
        using var app = new TestApp(store: store);
        app.Services.Audio.Start();
        Silence(app, off);
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Engine.IsMicrophoneHeard);
        using var window = new MainWindowScope(app);
        Assert.Contains("could not be saved", window.ViewModel.StatusStrip.Text, StringComparison.Ordinal);
        app.Quit();
        Assert.True(store.Stored == TestApp.SetUp);

        using var next = new TestApp(store: new(store.Stored), directory: app.Directory);
        next.Services.Audio.Start();

        Assert.False(next.Engine.WasMicrophoneHeard);
        Assert.Equal(!off, next.Engine.WasMicrophoneOpened);
        Assert.NotNull(next.Services.StartNote);
        Assert.True(next.Store.Stored.Audio.MicrophoneMix.Muted);
    }

    // With the voice changer on, what others hear is not silence, but it is not the real voice.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVoiceChangerThatCouldNotBeSavedDoesNotBringTheRealVoiceAtTheNextStart(bool wasSaved)
    {
        var store = new InMemorySettingsStore(TestApp.SetUp);
        using var app = new TestApp(store: store);
        app.Services.Audio.Start();
        store.FailWith = wasSaved ? null : new IOException("The disk is full.");
        app.Services.Audio.ChangeChanger(changer => changer with { On = true });
        store.FailWith = new IOException("The disk is full.");
        app.Settings.Save(settings => settings with { CloseToTray = !settings.CloseToTray });
        app.Quit();

        using var next = new TestApp(store: new(store.Stored), directory: app.Directory);
        next.Services.Audio.Start();

        Assert.False(next.Engine.WasMicrophoneHeard);
        Assert.Equal((wasSaved, !wasSaved), (next.Services.StartNote is null, next.Settings.Current.Audio.MicrophoneMix.Muted));
    }

    [AvaloniaFact]
    public void WhenNothingAtAllCanBeWrittenTheUserIsNotPromisedSilence()
    {
        var store = new InMemorySettingsStore(TestApp.SetUp) { FailWith = new IOException("The disk is gone.") };
        using var app = new TestApp(store: store);

        // Where the marker goes there is a folder, so it cannot be written.
        var markers = new[] { app.Services.Paths.SettingsDirectory, app.Services.Paths.LibraryDirectory }.Select(folder => Path.Combine(folder, MicrophoneGuard.MarkerFileName)).ToList();
        markers.ForEach(path => Directory.CreateDirectory(path));
        app.Services.Audio.Start();
        app.Services.Audio.SetMuted(Mic, true);
        Dispatcher.UIThread.RunJobs();
        using var window = new MainWindowScope(app);
        Assert.Contains("may be on at the next start", window.ViewModel.StatusStrip.Text, StringComparison.Ordinal);

        markers.ForEach(Directory.Delete);
        app.Settings.RetrySave();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("stays silent at the next start", window.ViewModel.StatusStrip.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void OnceAMuteIsSavedAfterAllTheNextStartObeysTheFile()
    {
        var store = new InMemorySettingsStore(TestApp.SetUp) { FailWith = new IOException("The disk is full.") };
        using var app = new TestApp(store: store);
        app.Services.Audio.Start();
        app.Services.Audio.SetMuted(Mic, true);

        store.FailWith = null;
        app.Settings.RetrySave();
        app.Services.Audio.SetMuted(Mic, false);
        app.Quit();

        using var next = new TestApp(store: new(store.Stored), directory: app.Directory);
        next.Services.Audio.Start();
        Assert.Null(next.Services.StartNote);
        Assert.True(next.Engine.IsMicrophoneHeard);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuittingBeforeAMuteIsSavedKeepsTheNextStartSilent(bool off)
    {
        // The save hangs, for example on a network folder, and quitting does not wait for ever.
        var store = new InMemorySettingsStore(TestApp.SetUp) { HoldSaves = new() };
        using var app = new TestApp(store: store);
        app.Services.Audio.Start();
        Silence(app, off);
        app.Quit(TimeSpan.FromMilliseconds(200));
        Assert.Contains(app.LogLines, line => line.Contains("the settings", StringComparison.Ordinal));

        using var next = new TestApp(directory: app.Directory);
        next.Services.Audio.Start();

        Assert.False(next.Engine.WasMicrophoneHeard);
        Assert.NotNull(next.Services.StartNote);
        store.HoldSaves.SetResult();
    }

    [AvaloniaFact]
    public void AMicrophoneTakenOutOfUseThatCouldNotBeSavedStaysClosedAtTheNextStart()
    {
        var store = new InMemorySettingsStore(TestApp.SetUp) { FailWith = new IOException("The disk is full.") };
        using var app = new TestApp(store: store);
        app.Services.Audio.Start();
        app.Services.Audio.SelectDevice(EndpointRole.Microphone, null);
        app.Quit();

        using var next = new TestApp(store: new(store.Stored), directory: app.Directory);
        next.Services.Audio.Start();

        Assert.False(next.Engine.WasMicrophoneOpened);
        Assert.NotNull(next.Services.StartNote);
    }

    [AvaloniaFact]
    public async Task AnEarlierSaveThatEndsAfterQuittingDoesNotUndoALaterOff()
    {
        var hold = new TaskCompletionSource();
        var store = new InMemorySettingsStore(TestApp.SetUp) { HoldSaves = hold };
        using var app = new TestApp(store: store);
        app.Services.Audio.Start();
        app.Settings.Save(settings => settings with { CloseToTray = true });
        app.Services.Audio.SetMicrophoneOn(false);
        app.Quit(TimeSpan.FromMilliseconds(200));

        // The first save works after all, and the process ends before the second one does.
        store.HoldSaves = new();
        var ended = new TaskCompletionSource();
        app.Settings.SaveEnded += (_, _) => ended.TrySetResult();
        hold.SetResult();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(VoiceSourceChoice.Microphone, store.Stored.Audio.EffectiveVoiceSource);

        using var next = new TestApp(store: new(store.Stored), directory: app.Directory);
        next.Services.Audio.Start();

        Assert.False(next.Engine.WasMicrophoneOpened);
        store.HoldSaves.SetResult();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterSettingsThatCouldNotBeReadTheMicrophoneIsSilentAndTheUserIsTold(bool wasReset)
    {
        using var app = new TestApp(loadProblem: wasReset ? SettingsLoadProblem.Reset : SettingsLoadProblem.NotOpened);
        app.Services.Audio.Start();
        using var window = new MainWindowScope(app);

        Assert.False(app.Engine.WasMicrophoneOpened);
        Assert.True(app.Engine.Channels[Mic].Muted);
        Assert.Equal(app.Services.StartNote, window.ViewModel.StatusStrip.Text);

        // Choosing the microphone again does not make it heard either; that takes an unmute.
        app.Services.Audio.SelectDevice(EndpointRole.Microphone, TestApp.Microphone);
        app.Services.Audio.SetMicrophoneOn(true);
        Assert.True(app.Engine.IsMicrophoneOpen);
        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);
    }

    [AvaloniaFact]
    public void NothingIsOpenedBeforeTheSetupIsDone()
    {
        using var app = new TestApp(TestApp.SetUp with { Setup = new() });

        app.Services.Audio.Start();
        app.Services.Audio.SetMuted(Mic, false);

        Assert.DoesNotContain(app.Engine.Calls, call => call.StartsWith("Start", StringComparison.Ordinal));
        Assert.False(app.Engine.IsRunning);
    }

    [AvaloniaFact]
    public void CompletingTheSetupStartsTheEngine()
    {
        using var app = new TestApp(TestApp.SetUp with { Setup = new() });
        app.Services.Audio.Start();

        app.Settings.Save(settings => settings with { Setup = new() { Completed = true } });

        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public void ChoosingADeviceByHandCountsAsTheSetup()
    {
        using var app = new TestApp(new());
        app.Services.Audio.Start();

        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Headphones);

        Assert.True(app.Settings.Current.Setup.Completed);
        Assert.Equal(EndpointState.Running, app.Engine.GetEndpointStatus(EndpointRole.Me).State);
        Assert.False(app.Engine.WasMicrophoneOpened);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATrialOpensTheMicrophoneMutedAndClosesItAtItsEnd(bool configurationWaits)
    {
        using var app = new TestApp(new());
        app.Services.Audio.Start();
        app.Services.Audio.Trial = TestApp.SetUp.Audio;
        Assert.True(app.Engine.IsMicrophoneOpen);
        if (configurationWaits)
        {
            app.Engine.HoldConfigure = new();
            app.Services.Audio.Trial = AudioControl.With(TestApp.SetUp.Audio, EndpointRole.Me, null);
        }

        app.Services.Audio.Trial = null;
        Assert.False(app.Engine.IsMicrophoneOpen);

        app.Engine.HoldConfigure?.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Engine.IsMicrophoneOpen);
        Assert.True(app.Engine.Configuration!.Me.IsNone);
        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.False(app.Settings.Current.Setup.Completed);
    }

    [AvaloniaFact]
    public void AnEngineThatRefusesIsToldAgainWithTheNextChange()
    {
        using var app = new TestApp();
        app.Engine.FailWith = new InvalidOperationException("Not now.");
        app.Services.Audio.Start();
        Assert.False(app.Engine.IsRunning);
        Assert.Contains(app.LogLines, line => line.Contains("InvalidOperationException 0x80131509", StringComparison.Ordinal));

        app.Services.Audio.SetMuted(Mic, true);

        Assert.True(app.Engine.IsMicrophoneOpen);
        Assert.False(app.Engine.WasMicrophoneHeard);
    }

    private static AppSettings Muted(AppSettings settings) => settings with
    {
        Audio = settings.Audio with { Channels = new() { Microphone = new() { Muted = true } } },
    };

    private static void Silence(TestApp app, bool off)
    {
        if (off)
        {
            app.Services.Audio.SetMicrophoneOn(false);
        }
        else
        {
            app.Services.Audio.SetMuted(Mic, true);
        }
    }

    private static IEnumerable<string> Configurations(TestApp app) => app.Engine.Calls.Where(call =>
        call.StartsWith("Start", StringComparison.Ordinal) || call.StartsWith("Configure", StringComparison.Ordinal));

    // The main window's view model without the window.
    private sealed class MainWindowScope(TestApp app) : IDisposable
    {
        public ViewModels.MainWindowViewModel ViewModel { get; } = new(app.Services);

        public void Dispose() => ViewModel.Dispose();
    }
}
