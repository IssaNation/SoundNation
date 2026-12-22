using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Audio.Import;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

public sealed class PlaybackTests
{
    [AvaloniaFact]
    public async Task PressStartsASoundAndStopsItAgain()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];

        app.Services.Playback.Press(sound);
        Assert.Equal(1, app.Engine.ActiveVoiceCount);

        app.Services.Playback.Press(sound);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task APausedSoundIsStoppedByAPressToo()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Playback.Play(sound);
        var voice = Voices(app)[0].Voice;

        app.Services.Playback.Pause(voice);
        Assert.Equal(VoicePlayState.Paused, Voices(app)[0].State);
        app.Services.Playback.Resume(voice);
        Assert.Equal(VoicePlayState.Playing, Voices(app)[0].State);
        app.Services.Playback.Pause(voice);
        app.Services.Playback.Press(sound);

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task ASoundCanPlayForTheUserAlone()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];

        app.Services.Playback.Preview(sound);

        var voice = Assert.Single(Voices(app));
        Assert.Equal(AudioOutputs.Me, voice.PlayingOn);
        Assert.True(app.Services.Playback.TryGetSound(voice.Tag, out var id));
        Assert.Equal(sound, id);
    }

    [AvaloniaFact]
    public async Task ASoundThatIsStoppedWhileItLoadsDoesNotStart()
    {
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(60) };
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];

        // Out of memory, so that it has to be loaded.
        EmptyMemory(app);
        var changes = new List<bool>();
        app.Services.Playback.LoadingChanged += (_, id) => changes.Add(app.Services.Playback.IsLoading(id));
        app.Services.Playback.Play(sound);
        Assert.True(app.Services.Playback.IsLoading(sound));
        app.Services.Playback.Press(sound);
        Assert.Equal([true, false], changes);

        await app.Services.Session.Cache!.PreloadAsync([sound]);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task ASoundThatIsNotInMemoryStartsOnceItIsLoaded()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        EmptyMemory(app);

        app.Services.Playback.Play(sound);
        await TestApp.WaitUntilAsync(() => !app.Services.Playback.IsLoading(sound));

        // On a very slow PC it is ready too late to start by itself, and says so.
        Assert.True(app.Engine.ActiveVoiceCount == 1 || app.Services.Notices.ActionText == "Play");
    }

    [AvaloniaFact]
    public async Task WithoutADeviceTheNoticeLeadsToTheDevices()
    {
        using var app = new TestApp(new() { Setup = new() { Completed = true } });
        await app.StartAsync();
        using var viewModel = new MainWindowViewModel(app.Services);
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];

        app.Services.Playback.Play(sound);

        Assert.Equal("Devices", app.Services.Notices.ActionText);
        app.Services.Notices.ActCommand.Execute(null);
        Assert.Equal(AppPage.Devices, viewModel.Page);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task AMissingFileIsSaidByName()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        EmptyMemory(app);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(app.Services.Paths.LibraryDirectory, "media")))
        {
            File.Delete(file);
        }

        app.Services.Playback.Play(sound);
        await TestApp.WaitUntilAsync(() => app.Services.Notices.Text is not null);

        Assert.StartsWith("Airhorn", app.Services.Notices.Text, StringComparison.Ordinal);
        Assert.False(app.Services.Playback.IsLoading(sound));
    }

    [AvaloniaFact]
    public void BeforeTheLibraryIsOpenTheCommandsDoNothing()
    {
        using var app = new TestApp();

        app.Services.Playback.Press(new SoundId(Guid.NewGuid()));
        app.Services.Playback.StopAll();

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaTheory]
    [InlineData(PlayMode.Stop, "1 playing", "none", "2 playing")]
    [InlineData(PlayMode.Pause, "1 playing", "1 paused", "1 playing")]
    [InlineData(PlayMode.Restart, "1 playing", "2 playing", "3 playing")]
    [InlineData(PlayMode.Overlap, "1 playing", "1 playing, 2 playing", "1 playing, 2 playing, 3 playing")]
    [InlineData(PlayMode.Hold, "1 playing", "none", "2 playing")]
    public async Task APressDoesWhatTheModeSays(PlayMode mode, params string[] expected)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Mode = mode });

        var voices = new List<VoiceId>();
        foreach (var after in expected)
        {
            app.Services.Playback.Press(sound);
            voices.AddRange(Voices(app).Select(voice => voice.Voice).Except(voices));
            var states = Voices(app).Select(voice => $"{voices.IndexOf(voice.Voice) + 1} {voice.State.ToString().ToLowerInvariant()}");
            Assert.Equal(after, string.Join(", ", states.DefaultIfEmpty("none")));
        }
    }

    [AvaloniaFact]
    public async Task ASoundThatPlaysWhileItsKeyIsHeldStopsWhenItIsLetGo()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Siren", "Airhorn");
        app.Services.Session.Library!.SetSoundPlay(sounds[0], new() { Mode = PlayMode.Hold, Loop = true });
        var playback = app.Services.Playback;

        playback.Press(sounds[0], isHeld: true);
        playback.Press(sounds[1], isHeld: true);
        Assert.Equal(2, app.Engine.ActiveVoiceCount);
        playback.Release(sounds[1]);
        Assert.Equal(2, app.Engine.ActiveVoiceCount);

        // Even if the mode was changed while it was held.
        app.Services.Session.Library!.SetSoundPlay(sounds[0], new());
        playback.Release(sounds[0]);
        Assert.True(playback.TryGetSound(Assert.Single(Voices(app)).Tag, out var left));
        Assert.Equal(sounds[1], left);
    }

    [AvaloniaFact]
    public async Task OneSoundAtATimeStopsTheOthersButNotForAPreview()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Siren", "Airhorn", "Bell");
        app.Settings.Save(settings => settings with { Sounds = settings.Sounds with { OneAtATime = true } });
        app.Services.Session.Library!.SetSoundPlay(sounds[0], new() { Mode = PlayMode.Overlap });
        var playback = app.Services.Playback;

        playback.Press(sounds[1]);
        playback.Press(sounds[0]);
        playback.Press(sounds[0]);
        var voice = Assert.Single(Voices(app));
        playback.Preview(sounds[2]);

        Assert.Equal(2, app.Engine.ActiveVoiceCount);
        Assert.Contains(voice, Voices(app));
    }

    [AvaloniaFact]
    public async Task ASoundPlaysForWhomItsSettingsSay()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Siren", "Airhorn");
        app.Services.Session.Library!.SetSoundPlay(sounds[0], new() { Audience = SoundAudience.Others });
        app.Services.Session.Library!.SetSoundPlay(sounds[1], new() { Audience = SoundAudience.Me });

        app.Services.Playback.Press(sounds[0]);
        app.Services.Playback.Press(sounds[1]);

        Assert.Equal([AudioOutputs.Others, AudioOutputs.Me], Voices(app).Select(voice => voice.PlayingOn));
    }

    [AvaloniaFact]
    public async Task APreviewIsApartFromWhatOthersHear()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        var playback = app.Services.Playback;

        // The next preview ends it.
        playback.Preview(sound);
        Assert.True(playback.IsPreviewing(sound));
        playback.Preview(sound);
        Assert.Empty(Voices(app));

        // A press plays the sound for everyone, and does not take the preview for it.
        playback.Preview(sound);
        playback.Press(sound);
        Assert.Equal(AudioOutputs.Both, Assert.Single(Voices(app)).PlayingOn);
        Assert.False(playback.IsPreviewing(sound));
    }

    [AvaloniaFact]
    public async Task TheMicrophoneIsSilentWhileOthersHearASoundThatAsksForIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Mode = PlayMode.Pause, MuteMicrophone = true });
        var microphone = app.Engine.Channels[EngineChannel.Microphone];
        var playback = app.Services.Playback;

        playback.Preview(sound);
        Assert.False(microphone.Muted);

        playback.Press(sound);
        Assert.True(microphone.Muted);
        Assert.False(app.Services.Audio.Microphone.Muted);
        playback.Press(sound);
        Assert.False(microphone.Muted);
        playback.Press(sound);
        Assert.True(microphone.Muted);

        // It ends by itself.
        app.Engine.End(Assert.Single(Voices(app)).Voice);
        Dispatcher.UIThread.RunJobs();
        Assert.False(microphone.Muted);
        Assert.False(app.Settings.Current.Audio.MicrophoneMix.Muted);
    }

    [AvaloniaFact]
    public async Task WhatTheUserMutedStaysMutedAfterTheSound()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { MuteMicrophone = true });
        var microphone = app.Engine.Channels[EngineChannel.Microphone];

        app.Services.Playback.Press(sound);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        app.Services.Playback.Press(sound);
        Assert.True(microphone.Muted);

        // And what is unmuted meanwhile is heard only afterwards.
        app.Services.Playback.Press(sound);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        Assert.True(microphone.Muted);
        app.Services.Playback.StopAll();
        Assert.False(microphone.Muted);
    }

    [AvaloniaFact]
    public async Task TheMicrophoneIsSilentBeforeASoundThatIsLoadedStarts()
    {
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(60) };
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { MuteMicrophone = true });
        EmptyMemory(app);
        var microphone = app.Engine.Channels[EngineChannel.Microphone];

        app.Services.Playback.Press(sound);
        Assert.True(app.Services.Playback.IsLoading(sound));
        Dispatcher.UIThread.RunJobs();
        Assert.True(microphone.Muted);

        app.Services.Playback.Press(sound);
        Assert.False(microphone.Muted);
    }

    [AvaloniaFact]
    public async Task ASoundThatOthersDoNotHearDoesNotSilenceTheMicrophone()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Library!.SetSoundPlay(sound, new() { Loop = true, MuteMicrophone = true });
        var microphone = app.Engine.Channels[EngineChannel.Microphone];

        app.Services.Playback.Press(sound);
        Assert.True(microphone.Muted);
        app.Services.Audio.SetMuted(EngineChannel.Sounds, true);
        Dispatcher.UIThread.RunJobs();
        Assert.False(microphone.Muted);
        app.Services.Audio.SetMuted(EngineChannel.Sounds, false);
        Dispatcher.UIThread.RunJobs();
        Assert.True(microphone.Muted);
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Others, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.False(microphone.Muted);
    }

    [AvaloniaFact]
    public async Task APreviewAndASoundThatIsLoadedForEveryoneDoNotTakeEachOthersPlace()
    {
        // The file is read when the test says so.
        using var isReadable = new ManualResetEventSlim(initialState: true);
        var decoder = new SoundFileDecoder();
        using var app = new TestApp(decoders: MediaDecoders.InThisProcess((file, name, options, cancellationToken) =>
        {
            isReadable.Wait(cancellationToken);
            return decoder.Decode(file, name, options, cancellationToken);
        }));
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        EmptyMemory(app);
        var playback = app.Services.Playback;
        isReadable.Reset();

        playback.Press(sound);
        playback.Preview(sound);
        Assert.True(playback.IsLoading(sound) && playback.IsPreviewing(sound));
        playback.Preview(sound);
        Assert.True(playback.IsLoading(sound) && !playback.IsPreviewing(sound));
        isReadable.Set();
        await TestApp.WaitUntilAsync(() => !playback.IsLoading(sound));

        Assert.True(
            Voices(app) is [{ PlayingOn: AudioOutputs.Both }] || app.Services.Notices.ActionText == "Play",
            "It neither started nor was too late.");
    }

    private static void EmptyMemory(TestApp app)
    {
        var cache = app.Services.Session.Cache!;
        var budget = cache.MemoryBudgetBytes;
        cache.MemoryBudgetBytes = 1;
        cache.MemoryBudgetBytes = budget;
    }

    private static VoiceInfo[] Voices(TestApp app)
    {
        var voices = new VoiceInfo[48];
        return voices[..app.Engine.GetVoices(voices)];
    }
}
