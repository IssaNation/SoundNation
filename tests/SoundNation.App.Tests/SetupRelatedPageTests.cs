using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The Devices, Microphone and Settings pages.
/// </summary>
public sealed class SetupRelatedPageTests
{
    [AvaloniaFact]
    public async Task TheDevicesPageNamesTheMicrophoneToChooseInDiscord()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);

        Assert.Equal(SetupBench.CableOutput.Name, bench.Find<TextBlock>("EndName").Text);
        Assert.False(bench.Find<StackPanel>("CableMissing").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task TheDevicesPageSaysWhereToGetACable()
    {
        using var bench = new SetupBench(new() { Setup = new() { Completed = true } });
        bench.App.Catalog.Devices = [SetupBench.Headphones, SetupBench.Microphone];
        await bench.ShowAsync(AppPage.Devices);

        bench.Press("MakerPageButton");

        Assert.Equal("https://vb-audio.com/Cable/", Assert.Single(bench.App.Dialogs.Opened).ToString());
    }

    [AvaloniaFact]
    public async Task TheTestSoundIsForTheUserOnly()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);

        bench.Press("ChimeButton");

        var voices = new VoiceInfo[48];
        Assert.Equal(1, bench.App.Engine.GetVoices(voices));
        Assert.Equal(AudioOutputs.Me, voices[0].PlayingOn);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFeedbackPairIsUsedOnlyAfterAQuestion(bool confirms)
    {
        using var bench = new SetupBench(SetupBench.Done with
        {
            Audio = SetupBench.Done.Audio with { Microphone = TestApp.Choose(SetupBench.CableOutput) },
        });
        bench.App.Engine.Problems[EndpointRole.Microphone] = EndpointProblem.FeedbackLoop;
        bench.App.Dialogs.Confirms = confirms;
        await bench.ShowAsync(AppPage.Devices);
        var button = bench.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => button is { Name: "UseAnywayButton", IsEffectivelyVisible: true });

        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Single(bench.App.Dialogs.Shown);
        Assert.Equal(confirms, bench.App.Settings.Current.Audio.IsFeedbackPairAllowed(SetupBench.CableInput.Id, SetupBench.CableOutput.Id));
    }

    [AvaloniaFact]
    public async Task TheSetupCanBeRunAgain()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);

        bench.Press("RunSetupButton");

        Assert.IsType<SetupPageViewModel>(bench.Page);
        Assert.False(bench.App.Engine.IsMicrophoneOpen);
    }

    [AvaloniaFact]
    public async Task TheMicrophonePageSaysWhatOthersHearNow()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Microphone);
        var page = (MicrophonePageViewModel)bench.Page;
        Assert.Equal($"Others hear you now, through {SetupBench.CableInput.Name}.", page.OthersHear);
        Assert.True(page.IsHeard);

        var checkedStatus = bench.App.Services.Audio.GetStatus(EndpointRole.Microphone);
        bench.App.Engine.SetStatus(checkedStatus with { Problem = EndpointProblem.FeedbackUnchecked });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Others do not hear you yet: your microphone is still being checked.", page.OthersHear);
        Assert.False(page.IsHeard);
        bench.App.Engine.SetStatus(checkedStatus);
        Dispatcher.UIThread.RunJobs();

        page.Level = 0;
        Assert.Equal("Others do not hear you: the level is at 0%.", page.OthersHear);
        page.Level = 1;
        page.IsMuted = true;
        Assert.Equal("Others do not hear you: you are muted.", page.OthersHear);
        page.IsMuted = false;

        bench.App.Services.Audio.SelectDevice(EndpointRole.Others, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Others do not hear you yet: no device is chosen for them.", page.OthersHear);
        Assert.True(page.NeedsOthers);
        bench.App.Engine.SetStatus(new()
        {
            Role = EndpointRole.Others,
            State = EndpointState.Waiting,
            Problem = EndpointProblem.NotPresent,
            DeviceName = SetupBench.CableInput.Name,
        });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal($"Others do not hear you: {SetupBench.CableInput.Name} is not running.", page.OthersHear);

        bench.App.Engine.SetStatus(new() { Role = EndpointRole.Microphone, State = EndpointState.Waiting, Problem = EndpointProblem.NotPresent });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Others do not hear you: your microphone is not running.", page.OthersHear);
        page.IsOn = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Others do not hear you: your microphone is off.", page.OthersHear);
        Assert.False(page.IsHeard);
    }

    [AvaloniaFact]
    public async Task HearingOneselfIsOffUntilTurnedOnAndTheSliderStaysAtZero()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Microphone);
        var page = (MicrophonePageViewModel)bench.Page;
        var channel = bench.App.Engine.Channels[EngineChannel.Microphone];
        Assert.False(page.HearsSelf);
        Assert.Equal(0, channel.Me);
        Assert.False(bench.Find<LevelSlider>("OwnLevelSlider").IsEffectivelyVisible);

        bench.Find<ToggleSwitch>("HearSelfSwitch").IsChecked = true;
        Assert.Equal(1, channel.Me);
        bench.Find<LevelSlider>("OwnLevelSlider").Level = 0;
        Assert.Equal(0, channel.Me);
        Assert.True(page.HearsSelf);
        bench.Find<LevelSlider>("OwnLevelSlider").Level = 0.4;

        // Coming back changes nothing.
        bench.App.Services.NavigateTo(AppPage.Soundboard);
        bench.App.Services.NavigateTo(AppPage.Microphone);
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.HearsSelf);
        Assert.Equal(0.4f, channel.Me);

        bench.Find<ToggleSwitch>("HearSelfSwitch").IsChecked = false;
        Assert.Equal(0, channel.Me);
    }

    [AvaloniaFact]
    public async Task HearingOneselfFollowsItsHotkeyWhileThePageIsOpen()
    {
        using var bench = new SetupBench(SetupBench.Done);
        bench.App.Services.Hotkeys.Set(HotkeyAction.HearYourself, HotkeySetting.For(Chord.Parse("F7")));
        await bench.ShowAsync(AppPage.Microphone);
        var toggle = bench.Find<ToggleSwitch>("HearSelfSwitch");

        Press();
        Assert.True(toggle.IsChecked);
        Assert.True(bench.Find<LevelSlider>("OwnLevelSlider").IsEffectivelyVisible);
        Press();
        Assert.False(toggle.IsChecked);

        // At 0 the slider stays, and the hotkey turns it up again.
        toggle.IsChecked = true;
        bench.Find<LevelSlider>("OwnLevelSlider").Level = 0;
        Assert.True(toggle.IsChecked);
        Press();
        Assert.True(toggle.IsChecked);
        Assert.Equal(1, bench.App.Engine.Channels[EngineChannel.Microphone].Me);

        void Press()
        {
            bench.App.Hotkeys.Press("F7");
            bench.App.Hotkeys.Release("F7");
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task TheMicrophonePageSaysWhenASoundMutesTheMicrophone()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Microphone);
        var page = (MicrophonePageViewModel)bench.Page;

        bench.App.Services.Audio.SilencingSounds = [SoundId.New()];
        Assert.Equal("Others do not hear you while a sound plays that mutes your microphone.", page.OthersHear);
        Assert.False(page.IsHeard);
        Assert.False(page.IsMuted);

        bench.App.Services.Audio.SilencingSounds = [];
        Assert.True(page.IsHeard);
    }

    [AvaloniaFact]
    public async Task TheSettingsPageSavesItsLists()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);
        Assert.Equal(SetupBench.Done.Sounds, bench.App.Settings.Current.Sounds);
        Assert.Null(bench.App.Settings.Current.Audio.BufferMilliseconds);

        Choose("LoudnessBox", "Louder");
        Choose("MemoryBox", "2 GB");
        Choose("BufferBox", "60 ms: safer");
        bench.Find<ToggleSwitch>("NormalizeSwitch").IsChecked = false;

        var settings = bench.App.Settings.Current;
        Assert.Equal((-14.0, 2048, 60), (settings.Sounds.TargetLufs, settings.Sounds.MemoryBudgetMb, settings.Audio.BufferMilliseconds));
        Assert.False(settings.Sounds.EffectiveNormalize);
        Assert.Equal(60, bench.App.Engine.Configuration!.BufferDuration.TotalMilliseconds);

        void Choose(string box, string name)
        {
            var list = bench.Find<ComboBox>(box);
            list.SelectedItem = list.Items.Single(item => item!.ToString() == name);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task ANumberFromTheSettingsFileThatIsInNoListStays()
    {
        using var bench = new SetupBench(SetupBench.Done with
        {
            Audio = SetupBench.Done.Audio with { BufferMilliseconds = 30 },
            Sounds = new() { TargetLufs = -20 },
        });
        await bench.ShowAsync(AppPage.Settings);

        Assert.Equal("30 ms", bench.Find<ComboBox>("BufferBox").SelectedItem!.ToString());
        Assert.Equal("-20 LUFS", bench.Find<ComboBox>("LoudnessBox").SelectedItem!.ToString());
        Assert.Equal(30, bench.App.Settings.Current.Audio.BufferMilliseconds);
        Assert.Equal(-20, bench.App.Settings.Current.Sounds.TargetLufs);
    }

    [AvaloniaFact]
    public async Task TheDataFolderOpens()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);

        bench.Press("DataFolderButton");

        var opened = Assert.Single(bench.App.Dialogs.Opened);
        Assert.True(opened.IsFile);
        Assert.True(Directory.Exists(opened.LocalPath));
        Assert.StartsWith(opened.LocalPath, bench.App.Services.Paths.LibraryDirectory, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaTheory]
    [InlineData("Devices")]
    [InlineData("Microphone")]
    [InlineData("Settings")]
    public async Task EveryControlHasAName(string page)
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(Enum.Parse<AppPage>(page));

        var controls = bench.Window.GetVisualDescendants().OfType<Control>()
            .Where(control => control is { Focusable: true, IsEffectivelyVisible: true, TemplatedParent: null })
            .ToList();

        Assert.NotEmpty(controls);
        Assert.All(controls, control => Assert.False(
            string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(control).GetName()),
            $"{control.GetType().Name} {control.Name} has no name."));
    }
}
