using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;

namespace SoundNation.App.Tests;

/// <summary>
/// The bar at the bottom of the soundboard.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class PlayerBarTests
{
    [AvaloniaFact]
    public async Task ItShowsTheNewestSoundAndHowManyMorePlay()
    {
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(4) };
        await app.StartAsync();
        var ids = await app.AddSoundsAsync("Airhorn", "Crickets", "Quack");
        var window = app.ShowWindow();
        var bar = BarOf(window);
        Assert.Equal((null, null, null, null), (bar.NowPlaying, bar.Sound, bar.TimeText, bar.MoreText));

        foreach (var id in ids)
        {
            app.Services.Playback.Play(id);
        }

        app.Engine.Move(new(3), TimeSpan.FromSeconds(1));
        app.Services.Poll.Tick();
        Assert.Equal(("Quack", "0:01 / 0:04", "+2 more"), (bar.NowPlaying, bar.TimeText, bar.MoreText));
        Assert.Equal(ids[2], bar.Sound!.Id);
        Assert.Equal(0.25, bar.Progress);

        app.Engine.End(new(3));
        app.Services.Poll.Tick();
        Assert.Equal(("Crickets", "0:00 / 0:04", "+1 more"), (bar.NowPlaying, bar.TimeText, bar.MoreText));
        Assert.Equal(0, bar.Progress);

        app.Services.Playback.StopAll();
        app.Services.Poll.Tick();
        Assert.Equal((null, null, null, null), (bar.NowPlaying, bar.Sound, bar.TimeText, bar.MoreText));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ThePauseButtonPausesAndResumesTheNewestSound()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var ids = await app.AddSoundsAsync("Airhorn", "Crickets");
        var window = app.ShowWindow();
        var button = Find<Button>(window, "PauseButton");
        Assert.False(button.IsEffectivelyEnabled);

        app.Services.Playback.Play(ids[0]);
        app.Services.Playback.Play(ids[1]);
        app.Services.Poll.Tick();
        Assert.Equal("Pause", ControlAutomationPeer.CreatePeerForElement(button).GetName());
        Click(button);
        app.Services.Poll.Tick();

        Assert.Equal([VoicePlayState.Playing, VoicePlayState.Paused], States(app));
        Assert.Equal("Resume", ControlAutomationPeer.CreatePeerForElement(button).GetName());
        Assert.Equal("Paused", Find<TextBlock>(window, "StateText").Text);

        Click(button);
        app.Services.Poll.Tick();
        Assert.Equal([VoicePlayState.Playing, VoicePlayState.Playing], States(app));
        Assert.Equal("Now playing", Find<TextBlock>(window, "StateText").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task WhenASoundEndsTheKeyboardStaysInTheBar()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        app.Services.Playback.Play(id);
        app.Services.Poll.Tick();
        Find<Button>(window, "PauseButton").Focus();

        app.Engine.End(new(1));
        app.Services.Poll.Tick();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<Button>(window, "StopAllButton").IsFocused);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TabGoesThroughTheBarInOrder(bool isPlaying)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        if (isPlaying)
        {
            app.Services.Playback.Play(id);
        }

        app.Services.Poll.Tick();
        window.GetVisualDescendants().OfType<Button>().Single(button => ControlAutomationPeer.CreatePeerForElement(button).GetName() == "Airhorn").Focus();

        var names = new List<string>();
        for (var i = 0; i < (isPlaying ? 4 : 3); i++)
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            names.Add(ControlAutomationPeer.CreatePeerForElement((Control)window.FocusManager!.GetFocusedElement()!).GetName());
        }

        string[] expected = isPlaying ? ["Pause", "Stop all", "Me", "Others"] : ["Stop all", "Me", "Others"];
        Assert.Equal(expected, names);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(EndpointRole.Me, "Only others hear this: Headphones is not connected.")]
    [InlineData(EndpointRole.Others, "Only you hear this: CABLE Input is not connected.")]
    public async Task ItSaysWhenOnlyOneOfTheChosenOutputsPlays(EndpointRole missing, string note)
    {
        using var app = new TestApp();
        app.Engine.Problems[missing] = EndpointProblem.NotPresent;
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var bar = BarOf(window);

        app.Services.Playback.Play(id);
        app.Services.Poll.Tick();
        Assert.Equal(note, bar.Note);
        Assert.Equal(note, Find<TextBlock>(window, "NoteText").Text);
        Assert.Equal(note.Split(':')[0], Find<TextBlock>(window, "ShortNoteText").Text);

        app.Services.Playback.StopAll();
        app.Services.Poll.Tick();
        Assert.Null(bar.Note);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AnOutputNobodyChoseIsNotMissed()
    {
        using var app = new TestApp(TestApp.SetUp with { Audio = TestApp.SetUp.Audio with { Others = null } });
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();

        app.Services.Playback.Play(id);
        app.Services.Poll.Tick();

        Assert.Equal("Airhorn", BarOf(window).NowPlaying);
        Assert.Null(BarOf(window).Note);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AnOutputThatEndsAMomentEarlierIsNotMissed()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        var bar = BarOf(window);

        bar.OnFrame(Frame(new(new(1), 0, VoicePlayState.Playing, AudioOutputs.Both, default, TimeSpan.FromSeconds(1))));
        bar.OnFrame(Frame(new(new(1), 0, VoicePlayState.Playing, AudioOutputs.Me, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1))));

        Assert.Null(bar.Note);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ASoundThatIsRenamedOrDeletedMeanwhileIsFollowed()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        app.Services.Playback.Play(id);
        app.Services.Poll.Tick();

        app.Services.Session.TryEdit(library => library.RenameSound(id, "Horn"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Horn", BarOf(window).NowPlaying);

        app.Services.Session.TryEdit(library => library.RemoveSounds([id]));
        Dispatcher.UIThread.RunJobs();
        app.Services.Poll.Tick();
        Assert.Null(BarOf(window).Sound);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AFrameAllocatesNothing()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var bar = new PlayerBarViewModel(app.Services);
        var voices = new VoiceInfo[2];
        var moves = 0;
        bar.ProgressChanged += () => moves++;
        Run(0, 200);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Run(200, 900);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(899, moves);

        // Within one second of the sound, so that the time in words stays.
        void Run(int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                for (var voice = 0; voice < voices.Length; voice++)
                {
                    voices[voice] = new(new(voice + 1), 0, VoicePlayState.Playing, AudioOutputs.Both, TimeSpan.FromMilliseconds(i), TimeSpan.FromSeconds(5));
                }

                bar.OnFrame(new() { Voices = voices, Me = i / 1000f, Others = i / 2000f });
            }
        }
    }

    [AvaloniaFact]
    public async Task TheBarHasOneHeightAndEverythingFitsAtEveryWidth()
    {
        using var app = new TestApp();
        app.Engine.Problems[EndpointRole.Me] = EndpointProblem.NotPresent;
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("A sound with quite a long name that never ends"))[0];
        var window = app.ShowWindow();
        window.Width = 1920;
        var bar = window.GetVisualDescendants().OfType<PlayerBar>().Single();

        // The bar's own width, because the menu beside it slides when the window's width changes. From the narrowest window to a wide one.
        for (var width = 535; width <= 1680; width += 15)
        {
            bar.Width = width;
            app.Services.Playback.StopAll();
            app.Services.Poll.Tick();
            Dispatcher.UIThread.RunJobs();
            var resting = bar.Bounds.Height;
            app.Services.Playback.Play(id);
            app.Services.Poll.Tick();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal((width, 122, 122), (bar.Bounds.Width, resting, bar.Bounds.Height));
            var sliders = Find<StackPanel>(window, "Sliders");
            var right = sliders.TranslatePoint(new(sliders.Bounds.Width, 0), bar)!.Value.X;
            Assert.True(right <= bar.Bounds.Width - 18, $"The sliders end at {right} of {width}.");
            Assert.True(Find<TextBlock>(window, "NowPlayingText").Bounds.Width > 60, $"There is no room for the name in a bar of {width}.");
            Assert.True(Find<PlayerBarProgress>(window, "ProgressLine").Bounds.Width > 150, $"There is no room for the progress in a bar of {width}.");
        }

        window.Close();
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["resting", "playing", "paused", "several", "one-output", "narrow", "narrow-one-output"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(5) };
        if (state.EndsWith("one-output", StringComparison.Ordinal))
        {
            app.Engine.Problems[EndpointRole.Me] = EndpointProblem.NotPresent;
        }

        await app.StartAsync();
        var ids = await app.AddSoundsAsync("Applause", "Drum roll");
        app.Services.Session.TryEdit(library => library.SetSoundLook(ids[1], "blue", "\U0001F941", null));
        var window = app.ShowWindow(Themes.Named(theme));
        window.Width = state.StartsWith("narrow", StringComparison.Ordinal) ? 640 : 1280;
        window.Height = 500;
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.55);
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Others, 0.72);
        if (state != "resting")
        {
            if (state is "several" or "narrow")
            {
                app.Services.Playback.Play(ids[0]);
                app.Services.Playback.Play(ids[0]);
            }

            app.Services.Playback.Play(ids[1]);
            var voice = new VoiceId(app.Engine.ActiveVoiceCount);
            app.Engine.Move(voice, TimeSpan.FromSeconds(2));
            if (state == "paused")
            {
                app.Services.Playback.Pause(voice);
            }

            app.Engine.Meters.Me.Update(0.1f, 480);
            app.Engine.Meters.Others.Update(0.3f, 480);
        }

        app.Services.Poll.Tick();
        using var picture = TestApp.Capture(window);
        Themes.Keep(picture, $"player-{state}-{theme}");
        Assert.Equal((int)window.Width, picture.PixelSize.Width);
        window.Close();
    }

    private static LiveFrame Frame(VoiceInfo voice) => new() { Voices = new([voice]) };

    private static VoicePlayState[] States(TestApp app)
    {
        var voices = new VoiceInfo[8];
        return [.. voices.Take(app.Engine.GetVoices(voices)).Select(voice => voice.State)];
    }

    private static PlayerBarViewModel BarOf(MainWindow window) =>
        ((SoundboardPageViewModel)((MainWindowViewModel)window.DataContext!).CurrentPage).PlayerBar;

    private static T Find<T>(MainWindow window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Button button)
    {
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The themes by name, and where pictures are kept if somebody wants them.</summary>
    internal static class Themes
    {
        public static ThemeVariant Named(string name) => name switch
        {
            "dark" or PseudoLanguage.Theme => ThemeVariant.Dark,
            "light" => ThemeVariant.Light,
            _ => FluentAvalonia.Styling.FluentAvaloniaTheme.HighContrastTheme,
        };

        public static void Keep(Bitmap picture, string name)
        {
            if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                picture.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
            }
        }
    }
}
