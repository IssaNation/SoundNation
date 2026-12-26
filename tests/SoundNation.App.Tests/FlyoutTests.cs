using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.App.Shell;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The small mixer at the tray icon.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class FlyoutTests
{
    private readonly Clock _clock = new();
    private readonly List<AppPage?> _opened = [];

    [AvaloniaFact]
    public void AClickOpensItWithTheKeyboardOnTheFirstFaderAndTheNextOneClosesIt()
    {
        using var app = new TestApp();
        var flyout = Create(app);

        Click(flyout);
        Assert.True(flyout.IsVisible);
        var focused = Assert.IsType<Slider>(flyout.FocusManager.GetFocusedElement());
        Assert.Equal("Game", focused.FindAncestorOfType<LevelSlider>()!.Header);

        Click(flyout);
        Assert.False(flyout.IsVisible);
        Click(flyout);
        Assert.True(flyout.IsVisible);
        flyout.Close();
    }

    [AvaloniaFact]
    public async Task ItReadsTheDevicesAgainIfTheyCouldNotBeRead()
    {
        using var app = new TestApp(TestApp.SetUp with { Outputs = new() { Order = [TestApp.Choose(TestApp.Headphones)] } });
        app.Catalog.IsUnavailable = true;
        await app.Services.Devices.Load();
        app.Catalog.IsUnavailable = false;
        var flyout = Create(app);

        Click(flyout);

        await TestApp.WaitUntilAsync(() => app.Services.Devices.IsRead);
        flyout.Close();
    }

    [AvaloniaFact]
    public void EscapeClosesIt()
    {
        using var app = new TestApp();
        var flyout = Create(app);
        Click(flyout);

        flyout.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(flyout.IsVisible);
        flyout.Close();
    }

    [AvaloniaFact]
    public void ItGoesAwayWithTheFocusAndTheClickThatTookItDoesNotOpenItAgain()
    {
        using var app = new TestApp();
        var flyout = Create(app);
        Click(flyout);

        // The button goes down on the icon, which takes the focus, and up again, which is the click.
        Leave(flyout);
        Assert.False(flyout.IsVisible);
        Click(flyout);
        Assert.False(flyout.IsVisible);

        Click(flyout);
        Assert.True(flyout.IsVisible);

        // A click long after is one to open it.
        Leave(flyout);
        _clock.Seconds = 2;
        Click(flyout);
        Assert.True(flyout.IsVisible);
        flyout.Close();
    }

    [AvaloniaFact]
    public void ItsControlsChangeTheMixerAndFollowIt()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var flyout = Create(app);
        Click(flyout);
        var faders = flyout.GetVisualDescendants().OfType<LevelSlider>().ToList();
        var mutes = flyout.Channels.GetVisualDescendants().OfType<ToggleButton>().ToList();
        Assert.Equal(["Game", "Chat", "Media", "Other"], faders.Select(fader => fader.Header));
        Assert.Equal(["Mute Game", "Mute Chat", "Mute Media", "Mute Other"], mutes.Select(AutomationProperties.GetName));

        faders[1].Level = 0.4;
        mutes[2].IsChecked = true;
        flyout.BalanceSlider.Value = -30;
        flyout.MuteMicrophoneButton.IsChecked = true;
        flyout.MuteEverythingButton.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([new(100, false), new(40, false), new(100, true), new(100, false)], app.Mixer.State.Channels);
        Assert.Equal((-30, true), (app.Mixer.State.Balance, app.Mixer.State.IsAllMuted));
        Assert.True(app.Services.Audio.Microphone.Muted);
        Assert.Equal("Game +30", flyout.BalanceText.Text);
        Assert.True(flyout.MicrophoneStaysText.IsVisible);
        Assert.Equal("Your microphone stays muted afterwards.", flyout.MicrophoneStaysText.Text);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Your microphone is on.", flyout.MicrophoneStaysText.Text);

        app.Mixer.State = MixerState.Empty with { Channels = [new(20, true), MixLevel.Neutral, MixLevel.Neutral, MixLevel.Neutral], Balance = 10 };
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([0.2, 1, 1, 1], faders.Select(fader => fader.Level));
        Assert.Equal([true, false, false, false], mutes.Select(mute => mute.IsChecked!.Value));
        Assert.Equal(10, flyout.BalanceSlider.Value);
        Assert.False(flyout.MuteMicrophoneButton.IsChecked);
        Assert.False(flyout.MuteEverythingButton.IsChecked);
        Assert.False(flyout.MicrophoneStaysText.IsVisible);

        // Showing it changed nothing.
        Assert.Equal((20, 10), (app.Mixer.State[MixerChannel.Game].Percent, app.Mixer.State.Balance));
        flyout.Close();
    }

    [AvaloniaFact]
    public void ClosedItFollowsNothingAndOpenedAgainItIsRight()
    {
        using var app = new TestApp();
        var viewModel = new FlyoutViewModel(app.Services, _opened.Add);
        var flyout = new FlyoutWindow(viewModel, _clock);
        Click(flyout);
        Click(flyout);
        var changes = 0;
        viewModel.PropertyChanged += (_, _) => changes++;

        app.Mixer.SetBalance(50);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        Assert.Equal(0, changes);

        Click(flyout);
        Assert.Equal(50, flyout.BalanceSlider.Value);
        Assert.Equal(0, app.Mixer.Watchers);
        flyout.Close();
    }

    [AvaloniaFact]
    public async Task ItSaysOnWhichDeviceTheUserHearsSounds()
    {
        using var app = new TestApp();
        var flyout = Create(app);
        Click(flyout);
        Assert.Equal("SoundNation uses no device for you now.", flyout.DeviceText.Text);

        app.Services.Audio.Start();
        await TestApp.WaitUntilAsync(() => flyout.DeviceText.Text == "You hear sounds on Headphones.");
        flyout.Close();
    }

    [AvaloniaFact]
    public async Task WithAnOrderTheOutputCanBeChosen()
    {
        using var app = new TestApp(WithOrder(SetupBench.Speakers, SetupBench.HeadsetOut, SetupBench.Headphones));
        app.Catalog.Devices = [SetupBench.Headphones, SetupBench.Speakers, SetupBench.CableInput, SetupBench.Microphone];
        await app.StartAsync();
        app.Services.DeviceNames.Set(SetupBench.Speakers.Id, "Desk");
        var flyout = Create(app);
        Click(flyout);
        await TestApp.WaitUntilAsync(() => flyout.OutputBox.SelectedItem is not null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(
            [("Desk", true), ("Headset (Buds Pro) (not connected)", false), ("Headphones (USB Audio)", true)],
            flyout.OutputBox.Items.OfType<OutputChoice>().Select(output => (output.Name, output.CanUse)));
        Assert.Equal("Headphones (USB Audio)", flyout.OutputBox.SelectedItem!.ToString());

        // The choice says it already.
        await TestApp.WaitUntilAsync(() => !flyout.DeviceText.IsVisible);
        Assert.Empty(app.WindowsOutput.Changes);

        flyout.OutputBox.SelectedIndex = 0;
        await TestApp.WaitUntilAsync(() => app.Services.Outputs.CurrentId == SetupBench.Speakers.Id && !app.Services.Outputs.IsSwitching);
        await app.Services.Devices.Load();
        Assert.Equal("Desk", flyout.OutputBox.SelectedItem!.ToString());
        Assert.Equal(SetupBench.Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);

        // If Windows does not take it, it shows what is so.
        app.WindowsOutput.Refuses = true;
        flyout.OutputBox.SelectedIndex = 2;
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        Assert.Equal("Desk", flyout.OutputBox.SelectedItem!.ToString());

        // Another program has chosen one that is not in the order.
        app.Catalog.Devices = [SetupBench.HeadsetIn with { Direction = AudioDeviceDirection.Render, Name = "Screen", IsDefault = true }, SetupBench.Speakers];
        await app.Services.Devices.Load();
        Assert.Equal("Screen", flyout.OutputBox.SelectedItem!.ToString());
        Assert.True(flyout.DeviceText.IsVisible);
        flyout.Close();
    }

    [AvaloniaFact]
    public void AMicrophoneThatIsOffCannotBeMuted()
    {
        using var app = new TestApp();
        app.Services.Audio.SetMicrophoneOn(false);
        var flyout = Create(app);
        Click(flyout);

        Assert.False(flyout.MuteMicrophoneButton.IsEnabled);
        app.Services.Audio.SetMicrophoneOn(true);
        Dispatcher.UIThread.RunJobs();
        Assert.True(flyout.MuteMicrophoneButton.IsEnabled);
        flyout.Close();
    }

    [AvaloniaTheory]
    [InlineData(MixerProblem.NoAccess, "Windows does not let")]
    [InlineData(MixerProblem.NoJournal, "The mixer is off")]
    public void AMixerThatDoesNotWorkSaysWhyAndLeadsToItsPage(MixerProblem problem, string begin)
    {
        using var app = new TestApp();
        app.Mixer.State = app.Mixer.State with { Problem = problem };
        var flyout = Create(app);
        Click(flyout);

        Assert.True(flyout.ProblemPanel.IsVisible);
        Assert.StartsWith(begin, flyout.ProblemText.Text, StringComparison.Ordinal);
        Assert.False(flyout.Channels.IsEffectivelyEnabled);
        Assert.False(flyout.BalanceSlider.IsEffectivelyEnabled);

        // It mutes SoundNation's own sounds and the microphone, whatever Windows says.
        Assert.True(flyout.MuteEverythingButton.IsEffectivelyEnabled);
        Press(flyout.ProblemLink);
        Assert.Equal([AppPage.Mixer], _opened);
        flyout.Close();
    }

    [AvaloniaFact]
    public void ItsButtonsOpenTheWindow()
    {
        using var app = new TestApp();
        var flyout = Create(app);
        Click(flyout);

        Press(flyout.OpenMixerButton);
        Press(flyout.OpenAppButton);

        Assert.Equal([AppPage.Mixer, null], _opened);
        flyout.Close();
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["usual", "muted", "problem", "outputs", "profile", "game"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp(state == "outputs" ? WithOrder(SetupBench.Headphones, SetupBench.Speakers) : SetupBench.Done);
        app.Catalog.Devices = [SetupBench.Headphones, SetupBench.CableInput, SetupBench.Microphone];
        await app.StartAsync();
        await app.Services.Devices.Load();
        app.Mixer.State = MixerState.Empty with
        {
            Channels = [new(80, false), MixLevel.Neutral, new(35, true), new(60, false)],
            Balance = 20,
            IsAllMuted = state == "muted",
            Problem = state == "problem" ? MixerProblem.NoAccess : MixerProblem.None,
        };
        app.Services.Audio.SetMuted(EngineChannel.Microphone, state == "muted");
        if (state is "profile" or "game")
        {
            var profile = app.Services.Profiles.Create("Elden Ring", "eldenring.exe");
            if (state == "game")
            {
                app.StartGame(profile);
            }
            else
            {
                app.Services.Profiles.Choose(profile);
            }
        }

        var flyout = Create(app);
        flyout.RequestedThemeVariant = PlayerBarTests.Themes.Named(theme);
        Click(flyout);

        using (var picture = TestApp.Capture(flyout))
        {
            PlayerBarTests.Themes.Keep(picture, $"flyout-{state}-{theme}");
        }

        flyout.Close();
    }

    private static AppSettings WithOrder(params AudioDeviceInfo[] devices) => SetupBench.Done with { Outputs = new() { Order = [.. devices.Select(TestApp.Choose)] } };

    private FlyoutWindow Create(TestApp app) => new(new(app.Services, _opened.Add), _clock);

    private static void Click(FlyoutWindow flyout)
    {
        flyout.Toggle();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Leave(FlyoutWindow flyout)
    {
        flyout.Leave();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Button button)
    {
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; }

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Seconds;
    }
}
