using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Shell;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The small bar over the game that shows what a hotkey changed.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class IndicatorTests
{
    [AvaloniaFact]
    public async Task AHotkeyShowsItAndTheNextOneUpdatesIt()
    {
        using var app = Create((HotkeyAction.GameQuieter, "F6"), (HotkeyAction.MuteEverything, "F7"));
        var indicator = new Indicator(app.Services);
        Assert.Null(indicator.Window);

        Press(app, "F6");
        var window = indicator.Window!;
        window.Duration = TimeSpan.FromHours(1);
        Press(app, "F6");
        Assert.True(window.IsVisible);
        Assert.Equal(("Game", "90%"), (window.NameText.Text, window.ValueText.Text));
        Assert.True(window.Bar.IsVisible);
        Assert.Equal(0.9, window.Bar.ColumnDefinitions[1].Width.Value, 6);

        Press(app, "F7");
        Assert.Same(window, indicator.Window);
        Assert.Equal(("Mute everything", "On"), (window.NameText.Text, window.ValueText.Text));
        Assert.False(window.Bar.IsVisible);

        window.Duration = TimeSpan.FromMilliseconds(1);
        Press(app, "F7");
        await TestApp.WaitUntilAsync(() => !window.IsVisible);

        window.Duration = TimeSpan.FromHours(1);
        Press(app, "F6");
        Assert.True(window.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TurnedOffItNeverShows()
    {
        using var app = Create((HotkeyAction.GameQuieter, "F6"));
        app.Settings.Save(settings => settings with { Hotkeys = settings.Hotkeys with { ShowChanges = false } });
        var indicator = new Indicator(app.Services);

        Press(app, "F6");

        Assert.Equal(95, app.Mixer.State[MixerChannel.Game].Percent);
        Assert.Null(indicator.Window);
    }

    [AvaloniaFact]
    public void AVolumeIsAPercentageOrMuted()
    {
        using var app = new TestApp();
        app.Mixer.SetChannel(MixerChannel.Chat, new(35, IsMuted: false));
        Assert.Equal(new("Chat", "35%", 0, 0.35) { HasBar = true }, IndicatorContent.For(HotkeyAction.ChatLouder, app.Services));

        app.Mixer.SetChannel(MixerChannel.Chat, new(35, IsMuted: true));
        var muted = new IndicatorContent("Chat", "Muted", 0, 0.35) { HasBar = true, IsMuted = true };
        Assert.Equal(muted, IndicatorContent.For(HotkeyAction.ChatQuieter, app.Services));

        app.Mixer.SetChannel(MixerChannel.Chat, new(35, IsMuted: false));
        app.Mixer.SetAllMuted(true);
        Assert.Equal(muted, IndicatorContent.For(HotkeyAction.ChatLouder, app.Services));
        Assert.Equal("On", IndicatorContent.For(HotkeyAction.MuteEverything, app.Services)!.Value);
        app.Mixer.State = app.Mixer.State with { Problem = MixerProblem.NoJournal };
        Assert.Equal("On, but not for apps", IndicatorContent.For(HotkeyAction.MuteEverything, app.Services)!.Value);
    }

    [AvaloniaTheory]
    [InlineData(0, "Middle", 0.5, 0.5)]
    [InlineData(-40, "Game +40", 0.3, 0.5)]
    [InlineData(100, "Chat +100", 0.5, 1)]
    public void TheBalanceStartsInTheMiddle(int balance, string value, double from, double to)
    {
        using var app = new TestApp();
        app.Mixer.SetBalance(balance);

        Assert.Equal(new("Balance", value, from, to) { HasBar = true, IsBalance = true }, IndicatorContent.For(HotkeyAction.BalanceToChat, app.Services));
    }

    [AvaloniaFact]
    public void TheMicrophoneIsShownToo()
    {
        using var app = new TestApp();
        var audio = app.Services.Audio;
        Assert.Equal(new("Microphone", "On"), IndicatorContent.For(HotkeyAction.MuteMicrophone, app.Services));
        Assert.Equal(new("Hear yourself", "Off"), IndicatorContent.For(HotkeyAction.HearYourself, app.Services));

        audio.SetMuted(EngineChannel.Microphone, true);
        audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        Assert.Equal(new("Microphone", "Muted"), IndicatorContent.For(HotkeyAction.MuteMicrophone, app.Services));
        Assert.Equal(new("Hear yourself", "On"), IndicatorContent.For(HotkeyAction.HearYourself, app.Services));

        // The end of "Mute everything" does not unmute it.
        Assert.Equal(new("Mute everything", "Off, microphone still muted"), IndicatorContent.For(HotkeyAction.MuteEverything, app.Services));
        audio.SetMuted(EngineChannel.Microphone, false);
        Assert.Equal(new("Mute everything", "Off"), IndicatorContent.For(HotkeyAction.MuteEverything, app.Services));
    }

    [AvaloniaTheory]
    [InlineData(VoiceChangingState.Off, "Off")]
    [InlineData(VoiceChangingState.Starting, "Loading...")]
    [InlineData(VoiceChangingState.Loading, "Loading...")]
    [InlineData(VoiceChangingState.Ready, "On")]
    [InlineData(VoiceChangingState.Failed, "Does not work now")]
    internal void TheChangedVoiceIsShownToo(VoiceChangingState state, string value)
    {
        using var app = new TestApp();
        app.Changer.Show(state);
        Assert.Equal(new("Changed voice", value), IndicatorContent.For(HotkeyAction.VoiceChanger, app.Services));

        app.Services.Audio.SetMicrophoneOn(false);
        Assert.Equal(app.Changer.IsOn ? "On, but your microphone is off" : "Off", IndicatorContent.For(HotkeyAction.VoiceChanger, app.Services)!.Value);
    }

    [AvaloniaTheory]
    [InlineData(HotkeyAction.OtherLouder, "Other")]
    [InlineData(HotkeyAction.BalanceToGame, "Balance")]
    public void AMixerThatDoesNotWorkPretendsNothing(HotkeyAction action, string name)
    {
        using var app = new TestApp();
        app.Mixer.State = app.Mixer.State with { Problem = MixerProblem.NoAccess };

        Assert.Equal(new(name, "Does not work now"), IndicatorContent.For(action, app.Services));
    }

    [AvaloniaFact]
    public async Task ASwitchOfTheOutputShowsWhereItWentOrWhyNot()
    {
        using var app = Create((HotkeyAction.SwitchOutput, "F8"));
        var indicator = new Indicator(app.Services);
        await app.Services.Devices.Load();
        Press(app, "F8");
        Assert.Equal(("Output", "No devices to switch between yet"), (indicator.Window!.NameText.Text, indicator.Window.ValueText.Text));

        app.Settings.Save(settings => settings with
        {
            Outputs = new() { Order = [TestApp.Choose(SetupBench.Speakers), TestApp.Choose(SetupBench.Headphones)] },
        });
        app.Catalog.Devices = [SetupBench.Headphones, SetupBench.Speakers];
        await app.Services.Devices.Load();
        app.Services.DeviceNames.Set(SetupBench.Speakers.Id, "Desk");
        Press(app, "F8");
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        Assert.Equal("Desk", indicator.Window.ValueText.Text);

        app.WindowsOutput.Refuses = true;
        Press(app, "F8");
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        Assert.Equal("Not switched", indicator.Window.ValueText.Text);
        indicator.Window.Close();
    }

    [AvaloniaTheory]
    [InlineData(HotkeyAction.StopAll)]
    [InlineData(HotkeyAction.Pause)]
    public void OtherHotkeysShowNothing(HotkeyAction action)
    {
        using var app = new TestApp();
        Assert.Null(IndicatorContent.For(action, app.Services));
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["level", "muted", "balance", "end", "output", "changer"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public void ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp();
        app.Mixer.SetChannel(MixerChannel.Media, new(65, IsMuted: state == "muted"));
        app.Mixer.SetBalance(-40);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        var window = new IndicatorWindow { Duration = TimeSpan.FromHours(1), RequestedThemeVariant = PlayerBarTests.Themes.Named(theme) };

        var action = state switch
        {
            "balance" => HotkeyAction.BalanceToGame,
            "end" => HotkeyAction.MuteEverything,
            "changer" => HotkeyAction.VoiceChanger,
            _ => HotkeyAction.MediaLouder,
        };
        app.Names.Add(SetupBench.Speakers.Name);
        app.Changer.Show(VoiceChangingState.Ready);
        app.Services.Audio.SetMicrophoneOn(state != "changer");
        window.Show(state == "output" ? new(Texts.Outputs_Output, SetupBench.Speakers.Name) : IndicatorContent.For(action, app.Services)!);
        using (var picture = TestApp.Capture(window))
        {
            PlayerBarTests.Themes.Keep(picture, $"indicator-{state}-{theme}");
        }

        window.Close();
    }

    private static TestApp Create(params (HotkeyAction Action, string Chord)[] hotkeys)
    {
        var app = new TestApp();
        app.Services.Hotkeys.RepeatDelay = TimeSpan.FromHours(1);
        app.Services.Hotkeys.Start();
        foreach (var (action, chord) in hotkeys)
        {
            app.Services.Hotkeys.Set(action, HotkeySetting.For(Chord.Parse(chord)));
        }

        Dispatcher.UIThread.RunJobs();
        return app;
    }

    private static void Press(TestApp app, string chord)
    {
        app.Hotkeys.Press(chord);
        app.Hotkeys.Release(chord);
        Dispatcher.UIThread.RunJobs();
    }
}
