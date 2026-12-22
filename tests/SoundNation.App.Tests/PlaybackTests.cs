using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

public sealed class PlaybackTests
{
    [AvaloniaFact]
    public async Task ToggleStartsASoundAndStopsItAgain()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];

        app.Services.Playback.Toggle(sound);
        Assert.Equal(1, app.Engine.ActiveVoiceCount);

        app.Services.Playback.Toggle(sound);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task APausedSoundIsStoppedByToggleToo()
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
        app.Services.Playback.Toggle(sound);

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
    }

    [AvaloniaFact]
    public async Task ASoundCanPlayForTheUserAlone()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];

        app.Services.Playback.Play(sound, AudioOutputs.Me);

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
        app.Services.Playback.Toggle(sound);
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

        app.Services.Playback.Toggle(new SoundId(Guid.NewGuid()));
        app.Services.Playback.StopAll();

        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Null(app.Services.Notices.Text);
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
