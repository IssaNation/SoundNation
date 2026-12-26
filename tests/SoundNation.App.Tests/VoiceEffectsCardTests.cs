using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.App.Tests;

/// <summary>
/// The effects on the voice: what the engine is told, what is saved, and the card on the Microphone page.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class VoiceEffectsCardTests
{
    private static readonly VoiceEffects MyEffects = VoicePresets.All[2].Effects with { Gain = 4, GateThreshold = -40 };

    private static readonly VoicePresetSettings Mine = new() { Id = "mine", Name = "Evening", Effects = new VoiceEffectSettings().With(MyEffects) };

    [AvaloniaFact]
    public async Task ASliderIsHeardAtOnceAndSavedOnceItRests()
    {
        using var app = await StartAsync(new() { On = true });
        var audio = app.Services.Audio;
        var (saves, calls) = (app.Store.Saved.Count, EffectsCalls(app));

        for (var gain = 1; gain <= 5; gain++)
        {
            audio.MoveEffects(audio.Voice.ChosenEffects with { Gain = gain });
            Assert.Equal(gain, app.Engine.VoiceEffects.Gain);
        }

        audio.MoveEffects(audio.Voice.ChosenEffects);
        Assert.Equal(calls + 5, EffectsCalls(app));
        Assert.Equal(saves, app.Store.Saved.Count);
        await TestApp.WaitUntilAsync(() => app.Store.Saved.Count > saves);
        Assert.Equal(saves + 1, app.Store.Saved.Count);
        Assert.Equal(5, app.Store.Stored.Audio.Voice.ChosenEffects.Gain);
        Assert.Equal(calls + 5, EffectsCalls(app));
    }

    [AvaloniaFact]
    public async Task QuittingSavesASliderThatStillMoves()
    {
        using var app = await StartAsync(new() { On = true });
        app.Services.Audio.MoveEffects(app.Services.Audio.Voice.ChosenEffects with { Bass = 3 });

        app.Quit();

        Assert.Equal(3, app.Store.Stored.Audio.Voice.ChosenEffects.Bass);
    }

    [AvaloniaFact]
    public async Task TheEngineIsToldOnlyWhatIsNew()
    {
        // From before the start on, and nothing at all while they are off.
        using var off = await StartAsync(new());
        off.Services.Audio.MoveEffects(off.Services.Audio.Voice.ChosenEffects with { Gain = 5 });
        off.Services.Audio.SetLevel(EngineChannel.Microphone, 0.5);
        off.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        Assert.Equal(default, off.Engine.VoiceEffects);

        using var on = await StartAsync(new() { On = true });
        Assert.Equal(VoicePresets.Clear.Effects, on.Engine.VoiceEffects);
        var calls = EffectsCalls(on);
        on.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        on.Services.Audio.SetLevel(EngineChannel.Sounds, 0.5);
        on.Services.Audio.SelectDevice(EndpointRole.Others, null);
        on.Services.Audio.SetOnlyForMe(true);
        on.Services.Audio.SetOnlyForMe(false);
        on.Settings.Save(settings => settings with { LowImpactMode = true });
        Assert.Equal(calls, EffectsCalls(on));
    }

    [AvaloniaFact]
    public async Task AMuteWhileASliderMovesIsNotTakenBackByItsSave()
    {
        using var app = await StartAsync(new() { On = true });
        var audio = app.Services.Audio;
        audio.MoveEffects(audio.Voice.ChosenEffects with { Gain = 7 });
        audio.SetMuted(EngineChannel.Microphone, true);
        audio.ChangeVoice(voice => voice with { On = false });

        Assert.Equal((7, false), (app.Store.Stored.Audio.Voice.ChosenEffects.Gain, app.Store.Stored.Audio.Voice.IsOn));
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.Equal(default, app.Engine.VoiceEffects);
    }

    [AvaloniaFact]
    public async Task OffThereIsOnlyTheSwitchAndTheFirstTimeOnIsClearVoice()
    {
        using var app = await StartAsync(new());
        using var page = new Page(app);
        Assert.Equal(["EffectsSwitch"], page.Shown());

        page.Switch("EffectsSwitch");

        Assert.Equal(VoicePresets.Clear.Effects, app.Engine.VoiceEffects);
        Assert.Equal((true, VoicePresets.ClearId), (app.Store.Stored.Audio.Voice.On, app.Store.Stored.Audio.Voice.Preset));
        Assert.Equal(VoicePresets.Clear, page.Card.Preset);
        Assert.False(page.Find<TextBlock>("ChangedText").IsEffectivelyVisible);
        Assert.Contains("OnlyForMeSwitch", page.Shown());

        page.Switch("EffectsSwitch");
        Assert.Equal(default, app.Engine.VoiceEffects);
        Assert.Equal(["EffectsSwitch"], page.Shown());
    }

    // A slider that gets its value before its limits would cut it and write it back.
    [AvaloniaFact]
    public async Task ShowingThePageChangesNothing()
    {
        VoiceEffects[] all =
        [
            .. VoicePresets.All.Select(preset => preset.Effects),
            MyEffects,
            VoicePresets.Clear.Effects with { Gate = true, GateThreshold = VoiceEffects.MinGateThreshold, Gain = VoiceEffects.MinGain, Bass = -VoiceEffects.MaxTone },
            VoicePresets.Clear.Effects with { Gate = true, GateThreshold = VoiceEffects.MaxGateThreshold, Gain = VoiceEffects.MaxGain, Bass = VoiceEffects.MaxTone },
            VoicePresets.Clear.Effects with { NoiseSuppressionStrength = 0.123, CompressorAmount = 0.987, Gain = 1.4, Mids = -2.6 },
        ];
        foreach (var effects in all)
        {
            using var app = await StartAsync(new() { On = true, Effects = new VoiceEffectSettings().With(effects) });
            var (settings, calls) = (app.Settings.Current, EffectsCalls(app));
            using var page = new Page(app);
            page.Open();
            app.Services.NavigateTo(AppPage.Soundboard);
            app.Services.NavigateTo(AppPage.Microphone);
            Dispatcher.UIThread.RunJobs();
            app.Services.Audio.SaveSliders();

            // Where the user is in the window is saved too.
            Assert.Equal(settings.Audio, app.Settings.Current.Audio);
            Assert.Equal(calls, EffectsCalls(app));
            Assert.Equal(effects, app.Engine.VoiceEffects);
        }
    }

    [AvaloniaFact]
    public async Task APresetIsChosenChangedAndBroughtBack()
    {
        using var app = await StartAsync(new() { On = true, Preset = VoicePresets.ClearId });
        using var page = new Page(app);
        var room = VoicePresets.All[1];

        page.Find<ComboBox>("PresetBox").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(room.Effects, app.Engine.VoiceEffects);
        Assert.Equal(room.Id, app.Store.Stored.Audio.Voice.Preset);
        Assert.False(page.Card.IsChanged);

        page.Slider("ThresholdSlider").Value = -40;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(-40, app.Engine.VoiceEffects.GateThreshold);
        Assert.Equal(room, page.Card.Preset);
        Assert.True(page.Find<TextBlock>("ChangedText").IsEffectivelyVisible);

        // The same value by hand is no change.
        page.Slider("ThresholdSlider").Value = room.Effects.GateThreshold;
        Dispatcher.UIThread.RunJobs();
        Assert.False(page.Find<TextBlock>("ChangedText").IsEffectivelyVisible);

        page.Switch("NoiseSuppressionSwitch");
        Assert.False(app.Engine.VoiceEffects.NoiseSuppression);
        Assert.False(page.Slider("StrengthSlider").IsEffectivelyVisible);
        page.Press("UndoChangesButton");
        Assert.Equal(room.Effects, app.Engine.VoiceEffects);
        Assert.Equal(room.Effects, app.Store.Stored.Audio.Voice.ChosenEffects);
        Assert.False(page.Card.IsChanged);
    }

    [AvaloniaFact]
    public async Task ChoosingWhileASliderStillMovesIsNotUndoneByIt()
    {
        using var app = await StartAsync(new() { On = true });
        using var page = new Page(app);
        page.Slider("StrengthSlider").Value = 10;

        page.Card.Preset = page.Card.Presets[2];
        app.Services.Audio.SaveSliders();

        Assert.Equal(VoicePresets.All[2].Effects, app.Engine.VoiceEffects);
        Assert.Equal(VoicePresets.All[2].Effects, app.Store.Stored.Audio.Voice.ChosenEffects);
    }

    [AvaloniaFact]
    public async Task AnOwnPresetIsSavedRenamedAndDeleted()
    {
        using var app = await StartAsync(new() { On = true });
        using var page = new Page(app);
        page.Slider("StrengthSlider").Value = 42;
        app.Dialogs.OnShow = dialog => Type(dialog, "  Evening  ");

        page.Press("SavePresetButton");

        var own = Assert.Single(app.Store.Stored.Audio.Voice.Presets);
        Assert.Equal(("Evening", own.Id), (own.Name, app.Store.Stored.Audio.Voice.Preset));
        Assert.Equal(0.42, own.Effects.NoiseSuppressionStrength);
        Assert.Equal("Evening", page.Card.Preset!.Name);
        Assert.False(page.Card.IsChanged);
        Assert.True(page.Find<Button>("MoreButton").IsEffectivelyVisible);

        // Its own name, in other letters, is not taken.
        app.Dialogs.OnShow = dialog => Type(dialog, "evening");
        await page.Card.RenameAsync();
        Assert.Equal("evening", Assert.Single(app.Store.Stored.Audio.Voice.Presets).Name);
        Assert.Equal("evening", page.Card.Preset!.Name);

        await page.Card.DeleteAsync();
        Assert.Single(app.Store.Stored.Audio.Voice.Presets);
        app.Dialogs.Confirms = true;
        var effects = app.Engine.VoiceEffects;
        await page.Card.DeleteAsync();
        Dispatcher.UIThread.RunJobs();

        // The voice stays, and no preset is chosen.
        Assert.Equal([Texts.VoiceEffects_SaveTitle, Texts.VoiceEffects_RenameTitle, "Delete evening?", "Delete evening?"], app.Dialogs.Shown);
        Assert.Empty(app.Store.Stored.Audio.Voice.Presets);
        Assert.Equal(VoicePresets.NoneId, app.Store.Stored.Audio.Voice.Preset);
        Assert.Equal(effects, app.Engine.VoiceEffects);
        Assert.Null(page.Card.Preset);
        Assert.False(page.Card.IsChanged || page.Card.IsOwn);
        Assert.Equal(-1, page.Find<ComboBox>("PresetBox").SelectedIndex);
    }

    // While the user types the name of the preset, the game ends or another profile goes on.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APresetHasTheEffectsThatWereThereWhenItsNameWasAskedFor(bool isStillOn)
    {
        using var app = await StartAsync(new() { On = true });
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Voice, isOwn: true);
        profiles.Choose(id);
        using var page = new Page(app);
        page.Slider("StrengthSlider").Value = 42;
        app.Dialogs.OnShow = dialog =>
        {
            profiles.Choose(isStillOn ? id : null);
            return Type(dialog, "Evening");
        };

        page.Press("SavePresetButton");

        var voice = app.Store.Stored.Audio.Voice;
        var own = Assert.Single(voice.Presets);
        Assert.Equal(0.42, own.Effects.NoiseSuppressionStrength);
        Assert.Equal(isStillOn, voice.Preset == own.Id);
        Assert.Equal(isStillOn, voice.ChosenEffects.NoiseSuppressionStrength == 0.42);
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Clear voice")]
    [InlineData(" evening ")]
    public async Task ANameThatIsEmptyOrTakenCannotBeSaved(string name)
    {
        using var app = await StartAsync(new() { On = true, Presets = [Mine] });
        using var page = new Page(app);
        var before = app.Settings.Current.Audio;
        app.Dialogs.OnShow = dialog =>
        {
            Type(dialog, name);
            var problem = ((StackPanel)dialog.Content!).Children.OfType<TextBlock>().Single();
            Assert.False(dialog.IsPrimaryButtonEnabled);
            Assert.Equal(name.Trim().Length > 0, problem.IsVisible);
            Assert.Equal(40, ((StackPanel)dialog.Content!).Children.OfType<TextBox>().Single().MaxLength);

            // Even if the dialog closed that way all the same.
            return FAContentDialogResult.Primary;
        };

        page.Press("SavePresetButton");

        Assert.Single(app.Dialogs.Shown);
        Assert.Same(before, app.Settings.Current.Audio);
    }

    [AvaloniaFact]
    public async Task ASliderIsUsedWithTheKeyboardAndSaysItsValueWithItsUnit()
    {
        using var app = await StartAsync(new() { On = true, Effects = new VoiceEffectSettings().With(VoicePresets.All[1].Effects) });
        using var page = new Page(app);
        page.Open();
        (string Slider, string Name, string Start, string Right, string PageUp, string End)[] sliders =
        [
            ("StrengthSlider", "Strength of the noise suppression", "100%", "100%", "100%", "100%"),
            ("ThresholdSlider", "The noise gate opens at", "-48 dB", "-47 dB", "-41 dB", "-10 dB"),
            ("AmountSlider", "Amount of the compressor", "25%", "30%", "50%", "100%"),
            ("GainSlider", "Gain", "0 dB", "+1 dB", "+4 dB", "+30 dB"),
        ];
        foreach (var (name, full, start, right, pageUp, end) in sliders)
        {
            var slider = page.Slider(name);
            var peer = ControlAutomationPeer.CreatePeerForElement(slider);
            var value = peer.GetProvider<IValueProvider>()!;
            Assert.Equal(full, peer.GetName());
            Assert.NotNull(peer.GetProvider<IRangeValueProvider>());
            Assert.Equal(start, value.Value);
            Assert.True(slider.Focus(NavigationMethod.Tab));

            page.Key(Key.Right);
            Assert.Equal(right, value.Value);
            page.Key(Key.PageUp);
            Assert.Equal(pageUp, value.Value);
            page.Key(Key.End);
            Assert.Equal(end, value.Value);
        }

        // Changes of the value are told too.
        var threshold = page.Slider("ThresholdSlider");
        var told = new List<object?>();
        var thresholdPeer = ControlAutomationPeer.CreatePeerForElement(threshold);
        thresholdPeer.PropertyChanged += (_, e) => told.Add(e.NewValue);
        thresholdPeer.GetProvider<IValueProvider>()!.SetValue("-33");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("-33 dB", told);
        Assert.Equal(-33, app.Engine.VoiceEffects.GateThreshold);
        Assert.Throws<ArgumentException>(() => thresholdPeer.GetProvider<IValueProvider>()!.SetValue("loud"));
    }

    // Dragged, it stops between the steps.
    [AvaloniaFact]
    public async Task ASliderGoesInWholeSteps()
    {
        using var app = await StartAsync(new() { On = true, Effects = new VoiceEffectSettings().With(VoicePresets.All[1].Effects) });
        using var page = new Page(app);
        var slider = page.Slider("ThresholdSlider");

        slider.Value = -44.7;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((-45, -45.0), (app.Engine.VoiceEffects.GateThreshold, slider.Value));
        slider.Value = -44.8;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((-45, "-45 dB"), (app.Engine.VoiceEffects.GateThreshold, slider.ValueText));
    }

    // The user sets the slider by looking at the bar, so a level has to be at the same place in both.
    [AvaloniaTheory]
    [InlineData(640)]
    [InlineData(1280)]
    public async Task TheGatesBarHasTheScaleOfItsSlider(double width)
    {
        using var app = await StartAsync(new() { On = true, Effects = new VoiceEffectSettings().With(VoicePresets.All[1].Effects) });
        using var page = new Page(app, width);
        var slider = page.Slider("ThresholdSlider");
        var bar = page.Find<PeakBar>("GateBar");
        foreach (var level in new[] { VoiceEffects.MinGateThreshold, -45, VoiceEffects.MaxGateThreshold })
        {
            slider.Value = level;
            app.Engine.Meters.Gate.Update((float)Math.Pow(10, level / 20.0), 480);
            app.Services.Poll.Tick();
            Dispatcher.UIThread.RunJobs();

            var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
            var middle = thumb.TranslatePoint(new(thumb.Bounds.Width / 2, 0), page.Window)!.Value.X;
            var end = bar.TranslatePoint(new(bar.Bounds.Width * PeakBar.FractionOf(bar.Peak, bar.Minimum, bar.Maximum), 0), page.Window)!.Value.X;
            Assert.True(Math.Abs(middle - end) < 1.5, $"At {level} dB, the slider is at {middle} and the bar at {end}.");
        }

        // Below it, and not in it.
        var gap = bar.TranslatePoint(default, page.Window)!.Value.Y
            - slider.GetVisualDescendants().OfType<Thumb>().Single().TranslatePoint(new(0, 0), page.Window)!.Value.Y;
        Assert.True(gap >= slider.GetVisualDescendants().OfType<Thumb>().Single().Bounds.Height - 1, $"{gap}");
    }

    [AvaloniaFact]
    public async Task OnlyForMeIsSwitchedOnThePageWhichSaysIt()
    {
        using var app = await StartAsync(new() { On = true });
        using var page = new Page(app);
        var toggle = page.Find<ToggleSwitch>("OnlyForMeSwitch");

        page.Switch("OnlyForMeSwitch");
        Assert.True(app.Services.Audio.IsOnlyForMe);
        Assert.Equal(Texts.OnlyForMe_On, page.ViewModel.OthersHear);

        // That it ends by leaving is in sight, and not only behind the question mark.
        Assert.Equal((true, Texts.OnlyForMe_Until), (page.Find<TextBlock>("OnlyForMeNote").IsEffectivelyVisible, page.Find<TextBlock>("OnlyForMeNote").Text));
        Assert.Equal((false, Texts.OnlyForMe_HearYourself), (page.ViewModel.CanChooseHearsSelf, page.ViewModel.HearsSelfHint));

        // To hear the difference the effects make.
        page.Switch("EffectsSwitch");
        Assert.True(toggle.IsEffectivelyVisible && app.Services.Audio.IsOnlyForMe);
        app.Services.Audio.SetLevel(EngineChannel.Microphone, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Texts.OnlyForMe_NoLevel, page.ViewModel.OthersHear);

        page.Switch("OnlyForMeSwitch");
        Assert.False(toggle.IsEffectivelyVisible || app.Services.Audio.IsOnlyForMe);
        Assert.Equal((true, Texts.Microphone_HearYourselfHint), (page.ViewModel.CanChooseHearsSelf, page.ViewModel.HearsSelfHint));

        // When it cannot be, the switch says why.
        page.Switch("EffectsSwitch");
        app.Services.Audio.SetMicrophoneOn(false);
        Dispatcher.UIThread.RunJobs();
        Assert.False(toggle.IsEffectivelyEnabled);
        Assert.Equal(Texts.OnlyForMe_NotNow, page.Find<TextBlock>("OnlyForMeNote").Text);
        Assert.True(page.Find<TextBlock>("OnlyForMeNote").IsEffectivelyVisible);
    }

    // The poll itself is tested in LivePollTests.
    [AvaloniaFact]
    public async Task TheGatesLevelMovesOnlyWhileThePageIsSeen()
    {
        using var app = await StartAsync(new() { On = true });
        using var page = new Page(app);
        app.Engine.Meters.Gate.Update(0.25f, 480);
        app.Services.Poll.Tick();
        Assert.Equal(0.25, page.Card.GatePeak);

        page.Window.Hide();
        app.Engine.Meters.Gate.Update(0.5f, 480);
        app.Services.Poll.Tick();
        Assert.Equal(0.25, page.Card.GatePeak);
        page.Window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0.5, page.Card.GatePeak);

        var card = page.Card;
        app.Services.NavigateTo(AppPage.Soundboard);
        app.Engine.Meters.Gate.Update(0.75f, 480);
        app.Services.Poll.Tick();
        Assert.Equal(0.5, card.GatePeak);
    }

    public static TheoryData<string, string, int> StatesAndThemes => new MatrixTheoryData<string, string, int>(
        ["off", "on", "changed", "own", "equalizer", "only-for-me"], ["dark", "light", "contrast", PseudoLanguage.Theme], [1280, 640]);

    [AvaloniaTheory]
    [MemberData(nameof(StatesAndThemes))]
    public async Task EveryStateCanBeDrawn(string state, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = await StartAsync(state switch
        {
            "off" => new(),
            "own" => new() { On = true, Presets = [Mine], Preset = Mine.Id, Effects = Mine.Effects },
            "equalizer" => new() { On = true, Preset = "broadcast", Effects = new VoiceEffectSettings().With(VoicePresets.All[2].Effects) },
            _ => new() { On = true, Preset = "noisy-room", Effects = new VoiceEffectSettings().With(VoicePresets.All[1].Effects) },
        });
        using var page = new Page(app, width, PlayerBarTests.Themes.Named(theme));
        app.Engine.Meters.Microphone.Update(0.2f, 480);
        app.Engine.Meters.Gate.Update(0.015f, 480);
        app.Services.Poll.Tick();
        if (state is "changed")
        {
            page.Slider("ThresholdSlider").Value = -41;
        }
        else if (state is "equalizer")
        {
            page.Open();
        }
        else if (state is "only-for-me")
        {
            page.Switch("OnlyForMeSwitch");
        }

        Dispatcher.UIThread.RunJobs();
        PlayerBarTests.Themes.Keep(TestApp.Capture(page.Window), $"voice-{state}-{width}-{theme}-1");

        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is not { Length: > 0 })
        {
            return;
        }

        // For who looks at them, the rest too: the card is longer than the window. All of it has been checked.
        var scroll = page.Window.GetVisualDescendants().OfType<MicrophonePage>().Single().GetVisualDescendants().OfType<ScrollViewer>().First();
        for (var part = 2; part < 10; part++)
        {
            var before = scroll.Offset;
            scroll.Offset = before.WithY(before.Y + (scroll.Viewport.Height * 0.9));
            Dispatcher.UIThread.RunJobs();
            if (scroll.Offset == before)
            {
                break;
            }

            PlayerBarTests.Themes.Keep(TestApp.Draw(page.Window), $"voice-{state}-{width}-{theme}-{part}");
        }
    }

    private static async Task<TestApp> StartAsync(VoiceSettings voice)
    {
        var app = new TestApp(TestApp.SetUp with { Audio = TestApp.SetUp.Audio with { Voice = voice } });
        await app.StartAsync();
        return app;
    }

    private static int EffectsCalls(TestApp app) => app.Engine.Calls.Count(call => call == "Effects");

    private static FAContentDialogResult Type(FAContentDialog dialog, string name)
    {
        ((StackPanel)dialog.Content!).Children.OfType<TextBox>().Single().Text = name;
        Dispatcher.UIThread.RunJobs();
        return FAContentDialogResult.Primary;
    }

    /// <summary>The Microphone page in the window.</summary>
    private sealed class Page : IDisposable
    {
        public Page(TestApp app, double width = 1280, Avalonia.Styling.ThemeVariant? theme = null)
        {
            Window = app.ShowWindow(theme);
            (Window.Width, Window.Height) = (width, width > 1000 ? 800 : 480);
            app.Services.NavigateTo(AppPage.Microphone);
            Dispatcher.UIThread.RunJobs();
        }

        public MainWindow Window { get; }

        public MicrophonePageViewModel ViewModel => (MicrophonePageViewModel)((MainWindowViewModel)Window.DataContext!).CurrentPage;

        public VoiceEffectsCardViewModel Card => ViewModel.Voice;

        private VoiceEffectsCard View => Window.GetVisualDescendants().OfType<VoiceEffectsCard>().Single();

        public T Find<T>(string name)
            where T : Control => View.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

        public ValueSlider Slider(string name) => Find<ContentControl>(name).GetVisualDescendants().OfType<ValueSlider>().Single();

        /// <summary>Gets the names of all that can be used in the card now.</summary>
        public IEnumerable<string?> Shown() => [.. View.GetVisualDescendants().OfType<Control>()
            .Where(control => control is not HelpMark && control is Button or ComboBox or RangeBase or Expander && control.IsEffectivelyVisible && control.TemplatedParent is null)
            .Select(control => control.Name)];

        /// <summary>Opens the part with the gain and the equalizer.</summary>
        public void Open()
        {
            Find<Expander>("MoreExpander").IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
        }

        public void Switch(string name)
        {
            var toggle = Find<ToggleSwitch>(name);
            Assert.True(toggle.IsEffectivelyVisible && toggle.IsEffectivelyEnabled);
            toggle.IsChecked = !toggle.IsChecked;
            Dispatcher.UIThread.RunJobs();
        }

        public void Press(string name)
        {
            var button = Find<Button>(name);
            Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
            ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();
        }

        public void Key(Key key)
        {
            Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            Window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose() => Window.Close();
    }
}
