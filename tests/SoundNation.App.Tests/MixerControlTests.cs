using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Mixer;
using SoundNation.Core.Tests.Mixer;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Tests;

public sealed class MixerControlTests : IDisposable
{
    private const string Game = "game.exe";

    private readonly TestApp _app = new();
    private readonly FakeWindows _windows = new(TimeProvider.System) { Devices = new() };
    private readonly FakeScreen _screen = new();
    private MixerControl? _mixer;

    private MixerSettings Saved => _app.Store.Stored.Mixer;

    public void Dispose()
    {
        _mixer?.Dispose();
        _mixer?.Stop(TimeSpan.FromSeconds(20));
        _app.Dispose();
    }

    [AvaloniaFact]
    public async Task ALevelIsThereAtOnceAndSavedWhenTheSliderRests()
    {
        var session = _windows.Open(Game);
        var mixer = Start();
        await TestApp.WaitUntilAsync(() => mixer.State.Apps.Length == 1);

        mixer.SetChannel(MixerChannel.Other, new(-5, IsMuted: false));
        mixer.SetChannel(MixerChannel.Other, new(50, IsMuted: false));
        mixer.SetApp(Game, new(140, IsMuted: false));
        mixer.SetBalance(-400);
        Assert.Equal((50, 100, -100), (mixer.State[MixerChannel.Other].Percent, mixer.State.Apps[0].Mix.Percent, mixer.State.Balance));
        Assert.Empty(_app.Store.Saved);
        await TestApp.WaitUntilAsync(() => session.Volume == 0.5f && mixer.State.Changes.Length == 1 && Saved.Balance == -100);
        Assert.Equal(50, Saved[MixerChannel.Other].Percent);
    }

    [AvaloniaFact]
    public async Task WhatIsNotASliderIsSavedAtOnce()
    {
        var session = _windows.Open(Game);
        var mixer = Start();
        await TestApp.WaitUntilAsync(() => mixer.State.Apps.Length == 1);

        mixer.SetApp(Game, new(30, IsMuted: true));
        Assert.Equal(new(30, IsMuted: true), Saved.App(Game).Mix);
        mixer.Move(Game, MixerChannel.Media);
        Assert.Equal(MixerChannel.Media, mixer.State.Apps[0].Channel);
        await TestApp.WaitUntilAsync(() => session.IsMuted);

        mixer.SetLeftAlone(Game, true);
        Assert.True(mixer.State.Apps[0].IsLeftAlone);
        Assert.Equal((MixerChannel.Media, true), (Saved.App(Game).Channel, Saved.App(Game).IsLeftAlone));
        await TestApp.WaitUntilAsync(() => (session.Volume, session.IsMuted) == (1, false));
    }

    [AvaloniaFact]
    public async Task ADeviceStaysAfterQuittingAndIsNoSetting()
    {
        var program = _windows.Open(Game).ProgramFile!;
        var mixer = Start();
        await TestApp.WaitUntilAsync(() => mixer.State is { CanChooseDevice: true, Apps.Length: 1 });

        mixer.SetDevice(Game, "Headset");
        await TestApp.WaitUntilAsync(() => mixer.State.DeviceChanges.Length == 1);
        Assert.Equal("Headset", mixer.State.Apps[0].Device?.Id);
        Assert.Empty(_app.Store.Saved);

        // It is known without waiting for a report, because there is none.
        _windows.Devices!.SetOutside(program, AppDeviceRole.Console, "Monitor");
        await mixer.LookAtDeviceAsync(Game);
        Assert.Equal(MixerDeviceKind.Mixed, mixer.State.Apps[0].Device?.Kind);

        mixer.SetLeftAlone(Game, true);
        mixer.SetDevice(Game, "Speakers");
        _app.Quit();
        Assert.Equal(["Monitor", "Headset", "Headset"], _windows.Devices[program]);
    }

    [AvaloniaFact]
    public async Task AnAppThatIsNotThereIsNotChanged()
    {
        var mixer = Start();
        mixer.SetApp(Game, new(30, IsMuted: true));
        mixer.Move(Game, MixerChannel.Media);
        mixer.SetLeftAlone(Game, true);
        await Task.Delay(1, TestContext.Current.CancellationToken);
        Assert.Empty(_app.Store.Saved);
    }

    [AvaloniaFact]
    public async Task QuittingSavesTheSlidersAndPutsEverythingBack()
    {
        var session = _windows.Open(Game);
        var mixer = Start();
        mixer.SetChannel(MixerChannel.Other, new(50, IsMuted: true));
        mixer.SetChannel(MixerChannel.Other, new(40, IsMuted: true));
        await TestApp.WaitUntilAsync(() => session.IsMuted);

        _app.Quit();
        Assert.Equal(new(40, IsMuted: true), Saved[MixerChannel.Other]);
        Assert.Equal((1, false), (session.Volume, session.IsMuted));
        Assert.True(_screen.IsDisposed);
    }

    [AvaloniaFact]
    public async Task QuittingDoesNotWaitForAWindowsThatHangs()
    {
        var session = _windows.Open(Game);
        using var isReleased = new ManualResetEventSlim();
        using var isHanging = new ManualResetEventSlim();
        _windows.OnSet = (_, _) =>
        {
            isHanging.Set();
            isReleased.Wait();
        };
        var mixer = Start();
        mixer.SetChannel(MixerChannel.Other, new(50, IsMuted: false));
        await TestApp.WaitUntilAsync(() => isHanging.IsSet);

        _app.Quit(TimeSpan.FromMilliseconds(200));
        Assert.Contains(_app.LogLines, line => line.Contains("the volume of other apps", StringComparison.Ordinal));
        isReleased.Set();
        Assert.True(mixer.Stop(TimeSpan.FromSeconds(20)));
        Assert.Equal(1, session.Volume);
    }

    [AvaloniaFact]
    public async Task RestoringSavesTheFadersBeforeItPutsAnythingBack()
    {
        var session = _windows.Open(Game);
        var mixer = Start();
        await TestApp.WaitUntilAsync(() => mixer.State.Apps.Length == 1);
        mixer.SetApp(Game, new(50, IsMuted: true));
        mixer.Move(Game, MixerChannel.Game);
        mixer.SetAllMuted(true);
        await TestApp.WaitUntilAsync(() => session.Volume == 0.5f);

        _app.Store.HoldSaves = new();
        var restoring = mixer.RestoreAsync();
        Assert.Equal((MixLevel.Neutral, false), (mixer.State.Apps[0].Mix, mixer.State.IsAllMuted));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0.5f, session.Volume);

        _app.Store.HoldSaves.SetResult();
        await TestApp.WaitUntilAsync(() => restoring.IsCompleted);
        Assert.True(await restoring);
        Assert.Equal((1, false), (session.Volume, session.IsMuted));
        Assert.Empty(mixer.State.Changes);
        Assert.Equal((MixerChannel.Game, MixLevel.Neutral), (Saved.App(Game).Channel, Saved.App(Game).Mix));
        Assert.False(_app.Engine.Channels[EngineChannel.Sounds].Muted);
    }

    [AvaloniaFact]
    public async Task WhatIsChosenAfterRestoringIsNotUndoneByIt()
    {
        var session = _windows.Open(Game);
        var program = session.ProgramFile!;
        var mixer = Start();
        await TestApp.WaitUntilAsync(() => mixer.State.Apps.Length == 1);
        mixer.SetApp(Game, new(50, IsMuted: true));
        mixer.SetDevice(Game, "Headset");
        await TestApp.WaitUntilAsync(() => mixer.State.DeviceChanges.Length == 1 && session.Volume == 0.5f);

        _app.Store.HoldSaves = new();
        var restoring = mixer.RestoreAsync();
        mixer.SetDevice(Game, "Speakers");
        mixer.SetChannel(MixerChannel.Other, new(40, IsMuted: false));
        Dispatcher.UIThread.RunJobs();
        Assert.False(restoring.IsCompleted);
        _app.Store.HoldSaves.SetResult();
        await TestApp.WaitUntilAsync(() => restoring.IsCompleted);
        await TestApp.WaitUntilAsync(() => session.Volume == 0.4f);
        Assert.Equal(["Speakers", "Speakers", "Speakers"], _windows.Devices![program]);
        Assert.False(Assert.Single(mixer.State.DeviceChanges).IsToPutBack);
    }

    [AvaloniaFact]
    public async Task RestoringWorksAlsoIfTheSettingsCannotBeSaved()
    {
        var session = _windows.Open(Game);
        var mixer = Start();
        mixer.SetChannel(MixerChannel.Other, new(50, IsMuted: false));
        await TestApp.WaitUntilAsync(() => session.Volume == 0.5f);
        _app.Store.FailWith = new IOException();
        var restoring = mixer.RestoreAsync();
        await TestApp.WaitUntilAsync(() => restoring.IsCompleted);
        Assert.True(await restoring);
        Assert.Equal(1, session.Volume);
    }

    [AvaloniaFact]
    public async Task MutingEverythingIsNotSavedExceptForTheMicrophone()
    {
        var session = _windows.Open(Game);
        var mixer = Start();
        await _app.StartAsync();
        var channels = _app.Engine.Channels;

        mixer.SetAllMuted(true);
        Assert.True(mixer.State.IsAllMuted);
        Assert.True(channels[EngineChannel.Microphone].Muted && channels[EngineChannel.Sounds].Muted);
        Assert.False(_app.Services.Audio.Sounds.Muted);
        await TestApp.WaitUntilAsync(() => session.IsMuted);
        Assert.Equal((true, false), (_app.Store.Stored.Audio.MicrophoneMix.Muted, _app.Store.Stored.Audio.SoundsMix.Muted));
        Assert.Equal(new MixerSettings(), Saved);

        // Unmuting the microphone in between is up to the user.
        _app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        mixer.SetAllMuted(true);
        Assert.False(channels[EngineChannel.Microphone].Muted);

        _app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        mixer.SetAllMuted(false);
        Assert.Equal((true, false), (channels[EngineChannel.Microphone].Muted, channels[EngineChannel.Sounds].Muted));
        await TestApp.WaitUntilAsync(() => !session.IsMuted);
    }

    [AvaloniaFact]
    public async Task MutingEverythingAndItsEndBothEndOnlyForMe()
    {
        var mixer = Start();
        await _app.StartAsync();
        var audio = _app.Services.Audio;
        audio.SetOnlyForMe(true);
        _app.Engine.WatchMicrophone();

        mixer.SetAllMuted(true);
        Assert.False(audio.IsOnlyForMe);
        Assert.False(_app.Engine.WasMicrophoneHeard || _app.Engine.IsMicrophoneHeardByUser);
        Assert.True(_app.Store.Stored.Audio.MicrophoneMix.Muted);

        // Its end too, although the microphone was not muted before.
        audio.SetMuted(EngineChannel.Microphone, false);
        audio.SetOnlyForMe(true);
        _app.Engine.WatchMicrophone();
        mixer.SetAllMuted(false);
        Assert.False(audio.IsOnlyForMe);
        Assert.False(_app.Engine.WasMicrophoneHeard || _app.Engine.IsMicrophoneHeardByUser);
        Assert.Null(_app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task SoundsThatTheUserMutedStayMutedAfterMutingEverything()
    {
        var mixer = Start();
        await _app.StartAsync();
        mixer.SetAllMuted(true);
        _app.Services.Audio.SetMuted(EngineChannel.Sounds, true);
        mixer.SetAllMuted(false);
        Assert.True(_app.Engine.Channels[EngineChannel.Sounds].Muted);
    }

    [AvaloniaFact]
    public async Task AnUnsortedAppThatFillsTheScreenIsAGameInThisRun()
    {
        var mixer = Start();
        _windows.Open("chrome.exe");
        await TestApp.WaitUntilAsync(() => mixer.State.Apps.Length == 1);
        Assert.False(_screen.IsWatching);

        var session = _windows.Open(Game);
        await TestApp.WaitUntilAsync(() => _screen.IsWatching);
        Assert.Equal(MixerChannel.Other, mixer.State.Apps.Single(app => app.Key == Game).Channel);

        // Something else is in front, then the game.
        _screen.Show(@"C:\Programs\chrome.exe");
        _screen.Show(@"C:\Programs\Game.exe");
        Assert.Equal(MixerChannel.Game, mixer.State.Apps.Single(app => app.Key == Game).Channel);
        mixer.SetChannel(MixerChannel.Game, new(50, IsMuted: true));
        await TestApp.WaitUntilAsync(() => session.Volume == 0.5f && !_screen.IsWatching);
        Assert.Empty(Saved.Apps);
    }

    [AvaloniaFact]
    public async Task TheScreenIsNotWatchedForAnAppWithoutSound()
    {
        var mixer = Start();
        var session = _windows.Open(Game, isActive: false);
        await TestApp.WaitUntilAsync(() => mixer.State.Apps.Length == 1);
        Assert.False(_screen.IsWatching);
        _windows.SetActive(session, true);
        await TestApp.WaitUntilAsync(() => _screen.IsWatching);
        _windows.SetActive(session, false);
        await TestApp.WaitUntilAsync(() => !_screen.IsWatching);
    }

    [AvaloniaFact]
    public async Task WhatPlaysToOthersIsNotChangedWhicheverDeviceThatIs()
    {
        var session = _windows.Open(Game, TestApp.Cable.Id);
        var mixer = Start();
        mixer.SetChannel(MixerChannel.Other, new(50, IsMuted: true));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal((1, false), (session.Volume, session.IsMuted));

        _app.Services.Audio.SelectDevice(EndpointRole.Others, TestApp.Headphones);
        await TestApp.WaitUntilAsync(() => session.IsMuted);
        _app.Services.Audio.SelectDevice(EndpointRole.Others, TestApp.Cable);
        await TestApp.WaitUntilAsync(() => !session.IsMuted);
    }

    [AvaloniaFact]
    public async Task MetersComeOnTheUiThreadUntilNobodyWatches()
    {
        _windows.Open(Game).Peak = 0.5f;
        var mixer = Start();
        var (first, second) = (0, 0);
        var watch = mixer.WatchMeters(meters =>
        {
            Dispatcher.UIThread.VerifyAccess();
            first += meters.Apps.ContainsKey(Game) ? 1 : 0;
        });
        var other = mixer.WatchMeters(_ => second++);
        await TestApp.WaitUntilAsync(() => first > 1 && second > 1);

        watch.Dispose();
        watch.Dispose();
        var (firstBefore, secondBefore) = (first, second);
        await TestApp.WaitUntilAsync(() => second > secondBefore + 1);
        Assert.Equal(firstBefore, first);
        other.Dispose();
    }

    private MixerControl Start()
    {
        _mixer = new(_app.Settings, _app.Services.Audio, _screen, _app.Services.Paths, _windows.Connect, _app.Services.Log.Write);
        _app.Services.Mixer = _mixer;
        return _mixer;
    }

    private sealed class FakeScreen : IFullScreenWatcher
    {
        private string? _program;

        public event EventHandler? ForegroundChanged;

        public bool IsWatching { get; set; }

        public bool IsDisposed { get; private set; }

        public string? FindProgram() => _program;

        public void Show(string program)
        {
            _program = program;
            if (IsWatching)
            {
                ForegroundChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Dispose() => IsDisposed = true;
    }
}
