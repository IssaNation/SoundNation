using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Audio.Import;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Core.Tests.Mixer;

namespace SoundNation.App.Tests;

/// <summary>
/// Profiles together with what else changes the settings. What a switch does with the settings is in <c>ProfileSwitchTests</c>.
/// </summary>
public sealed class ProfileControlTests
{
    [AvaloniaFact]
    public async Task ASliderThatWasJustMovedCountsForTheProfileThatWasOn()
    {
        using var app = new TestApp();
        await app.StartAsync();
        using var mixer = new MixerControl(app.Settings, app.Services.Audio, app.Programs, app.Services.Paths, new FakeWindows(TimeProvider.System).Connect, app.Services.Log.Write);
        app.Services.Mixer = mixer;
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game", "game.exe");
        Assert.Null(profiles.Active);

        mixer.SetChannel(MixerChannel.Chat, new(40, IsMuted: false));
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.5);
        profiles.Choose(id);
        Assert.True(profiles.IsOwn(ProfilePart.Volumes));
        Assert.Equal((40, 0.5f), (mixer.State[MixerChannel.Chat].Percent, app.Engine.Channels[EngineChannel.Sounds].Me));

        mixer.SetChannel(MixerChannel.Chat, new(70, IsMuted: false));
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.25);
        profiles.Choose(null);
        Assert.Equal((40, 0.5f), (mixer.State[MixerChannel.Chat].Percent, app.Engine.Channels[EngineChannel.Sounds].Me));

        profiles.Choose(id);
        Assert.Equal((70, 0.25f), (mixer.State[MixerChannel.Chat].Percent, app.Engine.Channels[EngineChannel.Sounds].Me));
        await TestApp.WaitUntilAsync(() => app.Store.Stored.Profiles.Active == id && app.Store.Stored.Mixer[MixerChannel.Chat].Percent == 70);
        mixer.Dispose();
        Assert.True(mixer.Stop(TimeSpan.FromSeconds(20)));
    }

    [AvaloniaFact]
    public async Task AnotherMicrophoneEndsOnlyForMeMutedInTheSameSave()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Microphone, isOwn: true);
        profiles.Choose(id);
        app.Services.Audio.SelectDevice(EndpointRole.Microphone, new("{other}", "Other", AudioDeviceDirection.Capture, 48000, 1));
        profiles.Choose(null);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        app.Services.Audio.SetOnlyForMe(true);
        Assert.True(app.Services.Audio.IsOnlyForMe);
        app.Engine.WatchMicrophone();
        var saves = app.Store.Saved.Count;

        profiles.Choose(id);

        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.Equal("{other}", app.Settings.Current.Audio.Microphone?.DeviceId);
        Assert.Equal(Texts.OnlyForMe_Ended, app.Services.Notices.Text);
        await TestApp.WaitUntilAsync(() => app.Store.Saved.Count > saves);
        Assert.True(app.Store.Saved[saves].Audio.MicrophoneMix.Muted);
        Assert.Equal("{other}", app.Store.Saved[saves].Audio.Microphone?.DeviceId);
    }

    [AvaloniaTheory]
    [InlineData(EndpointState.Waiting, EndpointProblem.NotPresent, true)]
    [InlineData(EndpointState.Failed, EndpointProblem.InUseExclusive, true)]
    [InlineData(EndpointState.Running, EndpointProblem.FeedbackUnchecked, true)]
    [InlineData(EndpointState.Opening, EndpointProblem.None, false)]
    [InlineData(EndpointState.Running, EndpointProblem.None, false)]
    public async Task WhoWasNotHeardWithTheirMicrophoneIsMutedWithAnother(EndpointState state, EndpointProblem problem, bool isMuted)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Microphone, isOwn: true);
        profiles.Choose(id);
        app.Services.Audio.SelectDevice(EndpointRole.Microphone, new("{other}", "Other", AudioDeviceDirection.Capture, 48000, 1));
        profiles.Choose(null);
        Assert.False(app.Services.Audio.Microphone.Muted);

        app.Engine.SetStatus(app.Engine.GetEndpointStatus(EndpointRole.Microphone) with { State = state, Problem = problem });
        var calls = app.Engine.Calls.Count;
        profiles.Choose(id);

        Assert.Equal("{other}", app.Settings.Current.Audio.Microphone?.DeviceId);
        Assert.Equal(EndpointState.Running, app.Engine.GetEndpointStatus(EndpointRole.Microphone).State);
        Assert.Equal((isMuted, !isMuted), (app.Services.Audio.Microphone.Muted, app.Engine.IsMicrophoneHeard));

        // Before its device is opened.
        Assert.Equal(isMuted ? "Mute Microphone" : "Configure Microphone", app.Engine.Calls[calls]);
        Assert.Equal(isMuted ? Texts.ProfileNotice_Muted : null, app.Services.Notices.Text);
        await app.Settings.FlushAsync();
        Assert.Equal(isMuted, app.Store.Stored.Audio.MicrophoneMix.Muted);

        // It is the user's again from now on.
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        profiles.Choose(null);
        Assert.False(app.Services.Audio.Microphone.Muted);
    }

    // During a trial the engine runs another microphone, so it does not know whether the user was heard before.
    [AvaloniaFact]
    public async Task AnotherMicrophoneIsMutedIfItComesWhileTheSetupTriesDevices()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Microphone, isOwn: true);
        profiles.Choose(id);
        app.Engine.Problems[EndpointRole.Microphone] = EndpointProblem.NotPresent;
        app.Services.Audio.SelectDevice(EndpointRole.Microphone, new("{other}", "Other", AudioDeviceDirection.Capture, 48000, 1));
        app.Engine.Problems.Clear();
        app.Services.Audio.Trial = TestApp.SetUp.Audio;
        Assert.Equal(EndpointState.Running, app.Engine.GetEndpointStatus(EndpointRole.Microphone).State);

        // In the menu of the tray.
        profiles.Choose(null);
        app.Services.Audio.Trial = null;
        Assert.False(app.Engine.IsMicrophoneHeard);
        Assert.True(app.Services.Audio.Microphone.Muted);
    }

    // The game ends while the app does not run, and nobody knows whether the user was heard with its microphone.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherMicrophoneIsMutedAtTheNextStart(bool isAnother)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        profiles.SetOwn(profiles.Create("Game", "game.exe"), ProfilePart.Microphone, isOwn: true);
        app.Programs.Show(app.Programs.Run(@"C:\game.exe", 1));
        profiles.Settle();
        Assert.NotNull(profiles.Active);
        if (isAnother)
        {
            app.Services.Audio.SelectDevice(EndpointRole.Microphone, new("{other}", "Other", AudioDeviceDirection.Capture, 48000, 1));
        }

        await app.Settings.FlushAsync();
        app.Quit();

        using var next = new TestApp(app.Store.Stored);
        next.Engine.WatchMicrophone();
        await next.StartAsync();
        Assert.Null(next.Services.Profiles.Active);
        Assert.Equal(TestApp.SetUp.Audio.Microphone?.DeviceId, next.Settings.Current.Audio.Microphone?.DeviceId);
        Assert.Equal((isAnother, !isAnother), (next.Services.Audio.Microphone.Muted, next.Engine.WasMicrophoneHeard));
        Assert.Equal(isAnother ? Texts.Start_AnotherMicrophone : null, next.Services.StartNote);
    }

    // A sound that asks for a silent microphone, such as music for a pause, is not heard by others in the profile.
    [AvaloniaFact]
    public async Task ASoundThatSilencesTheMicrophoneDoesSoThroughAllProfiles()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Loop"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Loop = true, MuteMicrophone = true });
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Quiet");
        profiles.Choose(id);
        app.Services.Audio.SetLevel(EngineChannel.Sounds, 0);

        // It begins where nobody hears it, so the microphone stays on until others do.
        app.Services.Playback.Press(sound);
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Engine.IsMicrophoneHeard);
        profiles.Choose(null);
        Assert.Equal(1, app.Engine.Channels[EngineChannel.Sounds].Level);
        Assert.False(app.Engine.IsMicrophoneHeard);

        // The profile makes it silent, and the microphone does not come on because of that.
        app.Engine.WatchMicrophone();
        profiles.Choose(id);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, app.Engine.Channels[EngineChannel.Sounds].Level);
        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.True(app.Services.Audio.SilencedBySound);
        Assert.False(app.Services.Audio.Microphone.Muted);

        // When the sound is over it does.
        app.Services.Playback.StopAll();
        Assert.True(app.Engine.IsMicrophoneHeard);

        // What the user does with the slider counts as ever.
        profiles.Choose(null);
        app.Services.Playback.Press(sound);
        Assert.False(app.Engine.IsMicrophoneHeard);
        app.Services.Audio.SetLevel(EngineChannel.Sounds, 0);
        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    [AvaloniaTheory]
    [InlineData(PlayMode.Restart)]
    [InlineData(PlayMode.Overlap)]
    public async Task ASoundThatIsPlayedAgainWhereNobodyHearsItDoesNotSilenceTheMicrophoneAnyMore(PlayMode mode)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Loop"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Loop = true, MuteMicrophone = true, Mode = mode });
        var profiles = app.Services.Profiles;
        var id = CreateQuiet(app);
        app.Services.Playback.Press(sound);
        var first = Assert.Single(app.Services.Session.Player!.GetVoices(sound));
        profiles.Choose(id);
        Assert.False(app.Engine.IsMicrophoneHeard);

        app.Services.Playback.Press(sound);
        if (mode == PlayMode.Overlap)
        {
            // The first one goes on until it is over.
            Dispatcher.UIThread.RunJobs();
            Assert.False(app.Engine.IsMicrophoneHeard);
            app.Engine.End(first.Voice);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Services.Playback.IsPlaying(sound));
        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    // The profile goes on when the engine plays the sound already, and the app does not know its voice yet.
    [AvaloniaFact]
    public async Task ASoundThatIsJustStartingKeepsTheMicrophoneSilentThroughASwitch()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Loop"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Loop = true, MuteMicrophone = true });
        var id = CreateQuiet(app);
        app.Engine.AfterPlay = () => app.Services.Profiles.Choose(id);
        app.Services.Playback.Press(sound);
        Assert.Equal(0, app.Engine.Channels[EngineChannel.Sounds].Level);
        Assert.False(app.Engine.IsMicrophoneHeard);

        app.Engine.End(Assert.Single(app.Services.Session.Player!.GetVoices(sound)).Voice);
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task ASoundThatIsLoadedWhereNobodyHearsItDoesNotTakeOverTheSilenceOfAnotherOne()
    {
        using var readable = new ManualResetEventSlim(initialState: true);
        var decoder = new SoundFileDecoder();
        using var app = new TestApp(decoders: MediaDecoders.InThisProcess((file, name, options, cancellationToken) =>
        {
            readable.Wait(cancellationToken);
            return decoder.Decode(file, name, options, cancellationToken);
        }));
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("First", "Second");
        foreach (var sound in sounds)
        {
            app.Services.Session.Library!.SetSoundPlay(sound, new() { MuteMicrophone = true });
        }

        var id = CreateQuiet(app);
        var cache = app.Services.Session.Cache!;
        cache.MemoryBudgetBytes = 1;
        readable.Reset();
        var playback = app.Services.Playback;
        try
        {
            playback.Press(sounds[0]);
            Assert.True(playback.IsLoading(sounds[0]));
            app.Services.Profiles.Choose(id);
            Assert.False(app.Engine.IsMicrophoneHeard);

            playback.Press(sounds[1]);
            Assert.False(app.Engine.IsMicrophoneHeard);
            playback.Stop(sounds[0]);
            Assert.True(playback.IsLoading(sounds[1]));
            Assert.True(app.Engine.IsMicrophoneHeard);
        }
        finally
        {
            playback.StopAll();
            readable.Set();
        }
    }

    [AvaloniaFact]
    public async Task ASoundThatBeginsWhereNobodyHearsItDoesNotTakeOverTheSilenceOfAnotherOne()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("First", "Second");
        foreach (var sound in sounds)
        {
            app.Services.Session.Library!.SetSoundPlay(sound, new() { Loop = true, MuteMicrophone = true });
        }

        var profiles = app.Services.Profiles;
        var id = CreateQuiet(app);
        app.Services.Playback.Press(sounds[0]);
        profiles.Choose(id);
        app.Services.Playback.Press(sounds[1]);
        Assert.False(app.Engine.IsMicrophoneHeard);

        // Also through one more profile.
        profiles.SetOwn(id, ProfilePart.Board, isOwn: true);
        app.Services.Playback.Stop(sounds[0]);
        Dispatcher.UIThread.RunJobs();
        Assert.True(app.Services.Playback.IsPlaying(sounds[1]));
        Assert.True(app.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task EveryChangeIsToldOnce()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        var changes = 0;
        profiles.Changed += (_, _) => changes++;

        var id = profiles.Create(" Game ", "Game.exe");
        Assert.Equal(1, changes);
        Assert.Equal(("Game", "game.exe"), (profiles.All[0].Name, profiles.All[0].Programs[0]));

        app.Services.Audio.SetMuted(EngineChannel.Microphone, !app.Services.Audio.Microphone.Muted);
        profiles.Choose(null);
        Assert.Equal(1, changes);

        profiles.Rename(id, "Other");
        profiles.SetPlayOn(id, new AudioDeviceChoice { DeviceId = "{headset}" });
        profiles.Choose(id);
        profiles.Delete(id);
        Assert.Equal(5, changes);
        Assert.Empty(profiles.All);
        Assert.Null(profiles.Active);
    }

    [AvaloniaFact]
    public void ANewNameIsFreeAndNotTooLong()
    {
        using var app = new TestApp();
        var profiles = app.Services.Profiles;
        Assert.Equal("Game", profiles.FindFreeName(" Game "));
        var id = profiles.Create("Game");
        Assert.True(profiles.IsTaken("GAME"));
        Assert.False(profiles.IsTaken("GAME", except: id));
        Assert.Equal("game (2)", profiles.FindFreeName("game"));
        Assert.Equal("Everyday (2)", profiles.FindFreeName("Everyday"));

        profiles.Create(profiles.FindFreeName("game"));
        Assert.Equal("Game (3)", profiles.FindFreeName("Game"));
        var name = new string('a', 60);
        Assert.Equal(name[..40], profiles.FindFreeName(name));
        profiles.Create(profiles.FindFreeName(name));
        Assert.Equal(name[..36] + " (2)", profiles.FindFreeName(name));
    }

    [AvaloniaFact]
    public void AProfileIsOnForAGameUntilTheUserChoosesIt()
    {
        using var app = new TestApp();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game", "game.exe");
        Assert.False(profiles.IsOnForGame);

        app.StartGame(id);
        Assert.True(profiles.IsOnForGame);
        Assert.Null(profiles.Chosen);

        profiles.Choose(id);
        Assert.False(profiles.IsOnForGame);
        Assert.Equal(id, profiles.Chosen?.Id);
    }

    // One where nobody hears the sounds. "Everyday" is on afterwards.
    private static string CreateQuiet(TestApp app)
    {
        var id = app.Services.Profiles.Create("Quiet");
        app.Services.Profiles.Choose(id);
        app.Services.Audio.SetLevel(EngineChannel.Sounds, 0);
        app.Services.Profiles.Choose(null);
        return id;
    }
}
