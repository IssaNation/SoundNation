using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views.Pages;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.Tests;

/// <summary>
/// The voice changer's card on the Microphone page.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class VoiceChangerCardTests
{
    private const string Engine = @"D:\Programs\RVC\RVC1006Nvidia";

    private static readonly NewVoice Fox = new("Fox", @"C:\Downloads\fox.pth", @"C:\Downloads\fox.index", new(5, 0, 0.5, 0.5)) { Bytes = 200L << 20 };
    private static readonly NewVoice Owl = new("Owl", @"C:\Downloads\owl.pth", null, VoiceTuning.Default) { Bytes = 100L << 20 };

    public static TheoryData<string> Problems => [.. Enum.GetNames<VoiceChangingProblem>()];

    [AvaloniaFact]
    public async Task WithoutAnEngineItSaysWhatIsNeededAndCannotBeTurnedOn()
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);

        Assert.Equal(["ChangerSwitch", "GetEngineButton", "ChooseEngineButton"], page.Shown());
        Assert.False(page.Find<ToggleSwitch>("ChangerSwitch").IsEffectivelyEnabled);
        Assert.True(page.Find<TextBlock>("NeedsText").IsEffectivelyVisible);
        Assert.False(page.Find<TextBlock>("StatusText").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task AFolderWithoutTheEngineIsToldWithWhatWasLookedFor()
    {
        using var app = await StartAsync();
        var (card, texts) = (CardOf(app), new List<object?>());
        card.Pick = pick => Task.FromResult(pick == VoicePick.Engine ? @"C:\Games" : null);
        card.FindEngine = _ => null;
        app.Dialogs.OnShow = dialog =>
        {
            texts.Add(((TextBlock)dialog.Content!).Text);
            return FAContentDialogResult.None;
        };

        await card.ChooseEngineCommand.ExecuteAsync(null);

        Assert.Equal([Texts.VoiceChanger_NotFoundTitle], app.Dialogs.Shown);
        Assert.Equal([Texts.VoiceChanger_NotFound], texts);
        Assert.Empty(app.Changer.Calls);
        Assert.True(card.NeedsEngine);
    }

    [AvaloniaFact]
    public async Task TheEngineIsUsedOnlyAfterTheUserAllowsItsFolderToBeRead()
    {
        using var app = await StartAsync();
        var (card, looked) = (CardOf(app), new List<string>());
        card.Pick = _ => Task.FromResult<string?>(@"D:\Programs\RVC");
        card.FindEngine = folder =>
        {
            looked.Add(folder);
            return Engine;
        };
        card.FindVoices = _ => [];

        await card.ChooseEngineCommand.ExecuteAsync(null);
        Assert.Equal([Texts.VoiceChanger_AllowTitle], app.Dialogs.Shown);
        Assert.Contains(Engine, app.Dialogs.Questions[0], StringComparison.Ordinal);
        Assert.Contains(Texts.VoiceChanger_AllowText, app.Dialogs.Questions[0], StringComparison.Ordinal);
        Assert.Empty(app.Changer.Calls);

        app.Dialogs.Confirms = true;
        await card.ChooseEngineCommand.ExecuteAsync(null);
        Assert.Equal([$"Use {Engine}"], app.Changer.Calls);
        Assert.Equal([@"D:\Programs\RVC", @"D:\Programs\RVC"], looked);
        Assert.True(card.HasEngine);
        Assert.Equal((Texts.VoiceChanger_NoVoices, false), (card.Status, card.IsBusy));
    }

    [AvaloniaFact]
    public async Task AnEngineThatCannotBeUsedIsToldAndNoVoicesAreOffered()
    {
        using var app = await StartAsync();
        var card = CardOf(app);
        card.Pick = _ => Task.FromResult<string?>(Engine);
        card.FindEngine = folder => folder;
        card.FindVoices = _ => [Fox];
        (app.Dialogs.Confirms, app.Changer.Refuses) = (true, true);

        await card.ChooseEngineCommand.ExecuteAsync(null);

        Assert.Equal([Texts.VoiceChanger_AllowTitle, Texts.VoiceChanger_NotUsableTitle], app.Dialogs.Shown);
        Assert.True(card.NeedsEngine);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoicesBesideTheEngineAreOfferedUnlessThereAreSome(bool hasVoices)
    {
        using var app = await StartAsync();
        if (hasVoices)
        {
            app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.EngineMissing, isOn: false);
        }

        var card = CardOf(app);
        card.Pick = _ => Task.FromResult<string?>(Engine);
        card.FindEngine = folder => folder;
        card.FindVoices = folder => folder == Engine ? [Fox, Owl] : [];
        app.Dialogs.Confirms = true;
        app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;

        await card.ChooseEngineCommand.ExecuteAsync(null);

        Assert.Equal(hasVoices ? [Texts.VoiceChanger_AllowTitle] : [Texts.VoiceChanger_AllowTitle, Texts.VoiceChanger_AddTitleFound], app.Dialogs.Shown);
        Assert.Equal(hasVoices ? 0 : 2, app.Changer.Added.Length);
        Assert.Equal(hasVoices ? "Mia" : "Fox", card.Voice?.Name);
    }

    [AvaloniaFact]
    public async Task WhileItLooksThereIsARingAndNothingElseToPress()
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        using var hold = new ManualResetEventSlim();
        var card = page.ViewModel.Changer;
        card.Pick = _ => Task.FromResult<string?>(Engine);
        card.FindEngine = _ =>
        {
            hold.Wait(TimeSpan.FromSeconds(20));
            return null;
        };

        var choosing = card.ChooseEngineCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["ChangerSwitch", "BusyRing"], page.Shown());
        Assert.Equal(Texts.VoiceChanger_Searching, page.Find<TextBlock>("StatusText").Text);

        hold.Set();
        await TestApp.WaitUntilAsync(() => choosing.IsCompleted);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("ChooseEngineButton", page.Shown());
        Assert.False(page.Find<TextBlock>("StatusText").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task APickerThatDoesNotOpenIsTold()
    {
        using var app = await StartAsync();
        var card = CardOf(app);
        card.Pick = _ => throw Marshal.GetExceptionForHR(unchecked((int)0x80040154))!;

        await card.ChooseEngineCommand.ExecuteAsync(null);

        Assert.Equal(Texts.Editor_PickerFailed, app.Services.Notices.Text);
        Assert.Empty(app.Dialogs.Shown);
    }

    [AvaloniaFact]
    public async Task ItIsTurnedOnAndOffAndSaysWhetherTheUserIsHeard()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Off);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var status = page.Find<TextBlock>("StatusText");
        Assert.False(status.IsEffectivelyVisible);

        page.Switch("ChangerSwitch");
        Assert.Equal((Texts.VoiceChanger_Starting, true), (status.Text, page.Find<FAProgressRing>("BusyRing").IsEffectivelyVisible));
        Assert.Contains("Nobody hears you", status.Text, StringComparison.Ordinal);
        Assert.Equal(Texts.Microphone_HeardChangerLoading, page.ViewModel.OthersHear);

        app.Changer.Show(VoiceChangingState.Loading);
        Assert.Contains("Nobody hears you", page.ViewModel.Changer.Status, StringComparison.Ordinal);

        app.Changer.Show(VoiceChangingState.Ready);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Texts.VoiceChanger_Ready, false), (status.Text, page.Find<FAProgressRing>("BusyRing").IsEffectivelyVisible));
        Assert.StartsWith("Others hear your changed voice now", page.ViewModel.OthersHear, StringComparison.Ordinal);

        app.Changer.Lose(true);
        Assert.Equal(Texts.VoiceChanger_Gaps, page.ViewModel.Changer.Status);
        Assert.StartsWith("Others hear your changed voice with gaps", page.ViewModel.OthersHear, StringComparison.Ordinal);
        app.Changer.SetShortDelay(true);
        Assert.Contains(Texts.VoiceChanger_ShortDelay, page.ViewModel.Changer.Status, StringComparison.Ordinal);
        Assert.Contains(Texts.VoiceChanger_More, page.ViewModel.Changer.Status, StringComparison.Ordinal);
        app.Changer.Lose(false);
        Assert.Equal(Texts.VoiceChanger_Ready, page.ViewModel.Changer.Status);

        page.Switch("ChangerSwitch");
        Assert.Equal(["On", "Short", "Off"], app.Changer.Calls);
        Assert.False(status.IsEffectivelyVisible);
        Assert.StartsWith("Others hear you now", page.ViewModel.OthersHear, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Problems))]
    public async Task EveryProblemSaysWhatHelps(string name)
    {
        var problem = Enum.Parse<VoiceChangingProblem>(name);
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Failed, problem);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var card = page.ViewModel.Changer;

        // Each has its own words, except that there is none for no reason.
        Assert.EndsWith(Texts.VoiceChanger_Silent, card.Status, StringComparison.Ordinal);
        Assert.False(card.IsBusy);
        Assert.Equal(Texts.Microphone_HeardChangerFailed, page.ViewModel.OthersHear);
        var expected = problem switch
        {
            VoiceChangingProblem.EngineMissing or VoiceChangingProblem.EngineNotAllowed => "ChooseAgainButton",
            VoiceChangingProblem.VoiceMissing or VoiceChangingProblem.Voice or VoiceChangingProblem.Index => null,
            _ => "RetryButton",
        };
        Assert.Equal(expected, page.Shown().SingleOrDefault(button => button is "ChooseAgainButton" or "RetryButton"));
        if (expected == "RetryButton")
        {
            page.Press(expected);
            Assert.Equal(["Retry"], app.Changer.Calls);
            Assert.True(card.IsBusy);
        }

        // Off, nobody is silent.
        app.Changer.Show(VoiceChangingState.Failed, problem, isOn: false);
        Assert.DoesNotContain("Nobody hears you", card.Status, StringComparison.Ordinal);
        Assert.StartsWith("Others hear you now", page.ViewModel.OthersHear, StringComparison.Ordinal);
    }

    // Without an engine or a voice the microphone is closed, which is not what the user has to hear about.
    [AvaloniaTheory]
    [InlineData(VoiceChangingState.NoEngine, true)]
    [InlineData(VoiceChangingState.NoVoice, true)]
    [InlineData(VoiceChangingState.PreparingEngine, false)]
    internal async Task WhileItHasNothingToChangeTheVoiceWithTheUserIsSilent(VoiceChangingState state, bool needsUser)
    {
        using var app = await StartAsync();
        app.Changer.Show(state, isOn: true);
        app.Engine.SetStatus(new() { Role = EndpointRole.Microphone, State = EndpointState.Off, Problem = EndpointProblem.VoiceSourceNone });
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        Assert.Equal(needsUser ? Texts.Microphone_HeardChangerFailed : Texts.Microphone_HeardChangerLoading, page.ViewModel.OthersHear);

        // One that does not work is something else.
        app.Engine.SetStatus(new() { Role = EndpointRole.Microphone, State = EndpointState.Waiting, Problem = EndpointProblem.NotPresent });
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(page.ViewModel.OthersHear, new[] { Texts.Microphone_HeardChangerFailed, Texts.Microphone_HeardChangerLoading });
    }

    [AvaloniaFact]
    public async Task NoTwoProblemsAreToldAlike()
    {
        using var app = await StartAsync();
        var card = CardOf(app);
        var texts = Enum.GetValues<VoiceChangingProblem>().Where(problem => problem != VoiceChangingProblem.None).Select(problem =>
        {
            app.Changer.Show(VoiceChangingState.Failed, problem);
            return card.Status;
        }).ToList();

        Assert.Equal(texts.Count, texts.Distinct().Count());
    }

    [AvaloniaFact]
    public async Task WhileTheMicrophoneIsOffThatIsSaidInstead()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.Memory);
        app.Services.Audio.SetMicrophoneOn(false);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var card = page.ViewModel.Changer;

        Assert.Equal((Texts.VoiceChanger_MicrophoneOff, false, false), (card.Status, card.CanRetry, card.IsBusy));
        app.Changer.Show(VoiceChangingState.Off);
        Assert.Null(card.Status);

        // What the user has to do first is said all the same.
        app.Changer.Have();
        Assert.Equal(Texts.VoiceChanger_NoVoices, card.Status);

        app.Changer.Show(VoiceChangingState.Loading);
        app.Services.Audio.SetMicrophoneOn(true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Texts.VoiceChanger_Loading, true), (card.Status, card.IsBusy));
    }

    // A slider that gets its value before its limits would cut it and write it back, and a list would choose.
    [AvaloniaFact]
    public async Task ShowingThePageChangesNothing()
    {
        VoiceTuning[] all = [VoiceTuning.Default, new(-24, -12, 0, 0), new(24, 12, 1, 1), new(1.4, -2.6, 0.123, 0.987)];
        foreach (var tuning in all)
        {
            using var app = await StartAsync();
            app.Changer.Show(VoiceChangingState.Ready);
            app.Changer.Tune(tuning);
            using var page = new MicrophoneDriver<VoiceChangerCard>(app);
            page.Open("ChangerExpander");
            app.Services.NavigateTo(AppPage.Soundboard);
            app.Services.NavigateTo(AppPage.Microphone);
            app.Changer.Show(VoiceChangingState.Loading);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal((1, tuning), (app.Changer.Tunings, app.Changer.Tuning));
            Assert.Empty(app.Changer.Calls);
        }
    }

    [AvaloniaFact]
    public async Task AVoiceIsChosenAndHasAnAccentOnlyWithAnIndex()
    {
        using var app = await StartAsync();
        app.Changer.Have(FakeVoiceChanging.Mia, FakeVoiceChanging.Robot);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        Assert.Equal(Texts.VoiceChanger_NoVoiceChosen, page.Find<TextBlock>("StatusText").Text);
        Assert.False(page.Find<Button>("VoiceMoreButton").IsEffectivelyVisible);
        Assert.False(page.Find<ToggleSwitch>("ChangerSwitch").IsEffectivelyEnabled);
        Assert.False(page.Find<ContentControl>("PitchSlider").IsEffectivelyVisible);

        page.Find<ComboBox>("VoiceBox").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.Slider("PitchSlider").IsEffectivelyVisible && page.Slider("AccentSlider").IsEffectivelyVisible);
        Assert.Equal("+12 semitones", page.Slider("PitchSlider").ValueText);
        Assert.Contains("Mia", AutomationProperties.GetName(page.Find<Button>("VoiceMoreButton")), StringComparison.Ordinal);

        page.Find<ComboBox>("VoiceBox").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.False(page.Slider("AccentSlider").IsEffectivelyVisible);
        Assert.Equal(["Choose mia", "Choose robot"], app.Changer.Calls);
        Assert.True(page.Find<ToggleSwitch>("ChangerSwitch").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task TheSlidersSayTheirValuesAndTheVoicesOwnOnesComeBack()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Ready);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        page.Open("ChangerExpander");
        Assert.False(page.Find<Button>("UndoTuningButton").IsEffectivelyVisible);

        // Mia's formants are two semitones up, which is a smaller person.
        (string Slider, string Name, string Start, string Right, string PageUp, string Home)[] sliders =
        [
            ("PitchSlider", "Pitch", "+12 semitones", "+13 semitones", "+24 semitones", "-24 semitones"),
            ("AccentSlider", "Accent", "75%", "80%", "100%", "0%"),
            ("SizeSlider", "Voice size", "-2", "-1", "+2", "-12"),
            ("LoudnessSlider", "Loudness", "25%", "30%", "50%", "0%"),
        ];
        foreach (var (name, full, start, right, pageUp, home) in sliders)
        {
            var slider = page.Slider(name);
            var peer = ControlAutomationPeer.CreatePeerForElement(slider);
            var value = peer.GetProvider<IValueProvider>()!;
            Assert.Equal((full, start), (peer.GetName(), value.Value));
            Assert.True(slider.Focus(NavigationMethod.Tab));
            page.Key(Key.Right);
            Assert.Equal(right, value.Value);
            page.Key(Key.PageUp);
            Assert.Equal(pageUp, value.Value);
            page.Key(Key.Home);
            Assert.Equal(home, value.Value);
        }

        Assert.Equal(new(-24, 12, 0, 0), app.Changer.Tuning);
        page.Slider("PitchSlider").Value = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("+1 semitone", page.Slider("PitchSlider").ValueText);

        page.Press("UndoTuningButton");
        Assert.Equal(FakeVoiceChanging.Mia.Tuning, app.Changer.Tuning);
        Assert.False(page.Find<Button>("UndoTuningButton").IsEffectivelyVisible);
        Assert.Equal(12, page.Slider("PitchSlider").Value);
    }

    [AvaloniaFact]
    public async Task TheRestIsSwitchedAndTheEngineRemovedAfterAQuestion()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Ready);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        page.Open("ChangerExpander");
        page.Switch("ShortDelaySwitch");
        page.Switch("KeepReadySwitch");
        Assert.Equal(["Short", "Keep"], app.Changer.Calls);
        Assert.Equal(app.Changer.EngineFolder, page.Find<TextBlock>("EnginePathText").Text);

        page.Press("RemoveEngineButton");
        Assert.Equal(2, app.Changer.Calls.Count);
        Assert.Contains(Texts.VoiceChanger_TurnsOff, app.Dialogs.Questions[0], StringComparison.Ordinal);

        app.Dialogs.Confirms = true;
        app.Changer.Show(VoiceChangingState.Off);
        page.Press("RemoveEngineButton");
        Assert.Equal(Texts.VoiceChanger_RemoveText, app.Dialogs.Questions[1]);
        Assert.Equal("Remove engine", app.Changer.Calls[^1]);
        Assert.Equal(["ChangerSwitch", "GetEngineButton", "ChooseEngineButton"], page.Shown());
    }

    [AvaloniaFact]
    public async Task AVoiceIsRenamedAndDeleted()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Ready);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var card = page.ViewModel.Changer;
        app.Dialogs.OnShow = dialog => Type(dialog, " Mia 2 ");
        await card.RenameAsync();
        Assert.Equal(("Mia 2", "Mia 2"), (card.Voice?.Name, (page.Find<ComboBox>("VoiceBox").SelectedItem as StoredVoice)?.Name));

        app.Dialogs.OnShow = dialog =>
        {
            Type(dialog, "robot");
            Assert.False(dialog.IsPrimaryButtonEnabled);
            return FAContentDialogResult.None;
        };
        await card.RenameAsync();
        Assert.Equal(["Rename mia"], app.Changer.Calls);

        await card.DeleteAsync();
        Assert.Contains("130", app.Dialogs.Questions[0], StringComparison.Ordinal);
        Assert.Contains(Texts.VoiceChanger_TurnsOff, app.Dialogs.Questions[0], StringComparison.Ordinal);
        Assert.Single(app.Changer.Calls);

        app.Dialogs.Confirms = true;
        app.Changer.Refuses = true;
        await card.DeleteAsync();
        Assert.Equal(Texts.VoiceChanger_NotDeleted.With("Mia 2"), app.Services.Notices.Text);
        app.Dialogs.OnShow = dialog => Type(dialog, "Mia 3");
        await card.RenameAsync();
        Assert.Equal(Texts.VoiceChanger_NotRenamed, app.Services.Notices.Text);

        app.Changer.Refuses = false;
        await card.DeleteAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((null, "Robot"), (card.Voice, Assert.Single(card.Voices).Name));
        Assert.Equal(-1, page.Find<ComboBox>("VoiceBox").SelectedIndex);
    }

    [AvaloniaFact]
    public async Task ASingleVoiceIsAddedWithItsNameAndWhereItIsFrom()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Off);
        var card = CardOf(app);
        card.Pick = pick => Task.FromResult(pick == VoicePick.Voice ? Fox.Model : null);
        card.FindVoice = _ => Fox;
        app.Dialogs.OnShow = dialog =>
        {
            var boxes = BoxesOf(dialog);
            Assert.Equal("Fox", boxes[0].Text);
            foreach (var (name, canAdd) in new[] { ("", false), ("  ", false), (" MIA ", false), (" Fox 2 ", true) })
            {
                boxes[0].Text = name;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(canAdd, dialog.IsPrimaryButtonEnabled);
                Assert.Equal(name == " MIA ", TextsOf(dialog).Contains(Texts.VoiceChanger_NameTaken));
            }

            boxes[1].Text = " A friend ";
            Assert.Contains(Texts.VoiceChanger_Trust, TextsOf(dialog));
            Assert.Contains("1 voice, 200.0 MB", TextsOf(dialog));
            return FAContentDialogResult.Primary;
        };

        await card.AddFileCommand.ExecuteAsync(null);

        Assert.Equal([Texts.VoiceChanger_AddTitleOne], app.Dialogs.Shown);
        Assert.Equal([Fox with { Name = "Fox 2", Origin = "A friend" }], app.Changer.Added);
        Assert.Equal(Texts.VoiceChanger_AddedOne, app.Services.Notices.Text);
        Assert.False(card.IsAdding);
    }

    [AvaloniaFact]
    public async Task OfSeveralVoicesTheUserPicksTheOnesTheyWant()
    {
        using var app = await StartAsync();
        app.Changer.Have();
        var card = CardOf(app);
        card.Pick = pick => Task.FromResult(pick == VoicePick.Folder ? @"C:\Downloads" : null);
        card.FindVoices = _ => [Fox, Owl];
        app.Dialogs.OnShow = dialog =>
        {
            var choices = dialog.GetLogicalDescendants().OfType<CheckBox>().ToList();
            Assert.Equal([Texts.VoiceChanger_All, "Fox, 200.0 MB", "Owl, 100.0 MB"], choices.Select(AutomationProperties.GetName));
            Assert.Contains("2 voices, 300.0 MB", TextsOf(dialog));
            Assert.Single(BoxesOf(dialog));
            (choices[1].IsChecked, choices[2].IsChecked) = (false, false);
            Assert.False(dialog.IsPrimaryButtonEnabled);
            choices[2].IsChecked = true;
            Assert.True(dialog.IsPrimaryButtonEnabled);
            Assert.Contains("1 voice, 100.0 MB", TextsOf(dialog));
            return FAContentDialogResult.Primary;
        };

        await card.AddFolderCommand.ExecuteAsync(null);

        Assert.Equal([Texts.VoiceChanger_AddTitleOther], app.Dialogs.Shown);
        Assert.Equal([Owl], app.Changer.Added);
    }

    // A training leaves dozens of states, and the user has made presets of the few that are good.
    [AvaloniaFact]
    public async Task OfManyVoicesThoseWithAPresetAreChosenAtFirst()
    {
        using var app = await StartAsync();
        app.Changer.Have();
        var card = CardOf(app);
        card.Pick = _ => Task.FromResult<string?>(@"C:\Downloads");
        card.FindVoices = _ => [Fox with { IsPreset = true }, Owl, Owl with { Name = "Owl 2" }];
        app.Dialogs.OnShow = dialog =>
        {
            var choices = dialog.GetLogicalDescendants().OfType<CheckBox>().ToList();
            Assert.Equal([null, true, false, false], choices.Select(choice => choice.IsChecked));
            Assert.Contains("1 voice, 200.0 MB", TextsOf(dialog));
            foreach (var isChosen in new[] { false, true, false, true })
            {
                ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(choices[0])).Toggle();
                Assert.All(choices, choice => Assert.Equal(isChosen, choice.IsChecked));
                Assert.Equal(isChosen, dialog.IsPrimaryButtonEnabled);
            }

            choices[1].IsChecked = false;
            Assert.Null(choices[0].IsChecked);
            return FAContentDialogResult.Primary;
        };

        await card.AddFolderCommand.ExecuteAsync(null);

        Assert.Equal(["Owl", "Owl 2"], app.Changer.Added.Select(voice => voice.Name));
    }

    [AvaloniaFact]
    public async Task WhereThereIsNoVoiceThatIsSaid()
    {
        using var app = await StartAsync();
        app.Changer.Have();
        var card = CardOf(app);
        card.Pick = _ => Task.FromResult<string?>(@"C:\Downloads\game.pth");
        card.FindVoice = _ => null;
        card.FindVoices = _ => [];

        await card.AddFileCommand.ExecuteAsync(null);
        await card.AddFolderCommand.ExecuteAsync(null);

        Assert.Equal([Texts.VoiceChanger_NoneFoundTitle, Texts.VoiceChanger_NoneFoundTitle], app.Dialogs.Shown);
        Assert.Empty(app.Changer.Added);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyingShowsHowFarItIsAndCanBeEnded(bool throws)
    {
        using var app = await StartAsync();
        app.Changer.Have();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var card = page.ViewModel.Changer;
        card.Pick = _ => Task.FromResult<string?>(@"C:\Downloads");
        card.FindVoices = _ => [Fox, Owl];
        app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;
        IProgress<double>? progress = null;
        app.Changer.Copy = async (_, report, cancellation) =>
        {
            progress = report;
            report!.Report(0.5);
            await Task.Delay(Timeout.Infinite, cancellation).ContinueWith(_ => { }, TaskScheduler.Default);
            return throws ? throw new OperationCanceledException(cancellation) : 1;
        };

        var adding = card.AddFolderCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => card.Added == 0.5);
        Assert.Equal(Texts.VoiceChanger_AddingOther.With(2), page.Find<TextBlock>("AddingText").Text);
        Assert.True(page.Find<ProgressBar>("AddingBar").IsEffectivelyVisible);
        Assert.False(page.Find<Button>("AddVoiceButton").IsEffectivelyEnabled);

        page.Press("CancelAddingButton");
        await TestApp.WaitUntilAsync(() => adding.IsCompleted);
        progress!.Report(0.9);
        Dispatcher.UIThread.RunJobs();

        // Nothing is wrong: it is what the user wanted.
        Assert.Equal([Texts.VoiceChanger_AddTitleOther], app.Dialogs.Shown);
        Assert.Null(app.Services.Notices.Text);
        Assert.Equal((false, 0.5), (card.IsAdding, card.Added));
        Assert.True(page.Find<Button>("AddVoiceButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task WhatCouldNotBeCopiedIsTold()
    {
        using var app = await StartAsync();
        app.Changer.Have();
        var card = CardOf(app);
        card.Pick = _ => Task.FromResult<string?>(@"C:\Downloads");
        card.FindVoices = _ => [Fox, Owl];
        app.Changer.Copy = (_, _, _) => Task.FromResult(1);
        string? told = null;
        app.Dialogs.OnShow = dialog =>
        {
            told = (dialog.Content as TextBlock)?.Text;
            return FAContentDialogResult.Primary;
        };

        await card.AddFolderCommand.ExecuteAsync(null);

        Assert.Equal([Texts.VoiceChanger_AddTitleOther, Texts.VoiceChanger_NotAddedTitle], app.Dialogs.Shown);
        Assert.Equal(Texts.VoiceChanger_NotAdded.With(1, 2), told);
    }

    [AvaloniaFact]
    public async Task AProfileThatHasItsOwnSaysSo()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Off);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var note = page.Find<TextBlock>("ChangerProfileNote");
        Assert.False(note.IsEffectivelyVisible);

        MakeProfile(app);
        Dispatcher.UIThread.RunJobs();

        // Whether a profile can have it is up to the profiles.
        Assert.Equal(page.ViewModel.Changer.ProfileNote is not null, note.IsEffectivelyVisible);
        Assert.Equal(page.ViewModel.Changer.ProfileNote, note.Text);
    }

    [AvaloniaFact]
    public async Task ThePageLetsGoOfItWhenItIsLeft()
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var card = page.ViewModel.Changer;
        app.Services.NavigateTo(AppPage.Soundboard);

        app.Changer.Show(VoiceChangingState.Ready);
        Assert.Null(card.Status);

        app.Services.NavigateTo(AppPage.Microphone);
        Assert.Equal(Texts.VoiceChanger_Ready, card.Status);
    }

    public static TheoryData<string, string, int> StatesAndThemes => new MatrixTheoryData<string, string, int>(
        ["none", "preparing", "no-voices", "no-voice", "off", "loading", "ready", "more", "not-allowed", "memory", "adding", "microphone-off"],
        ["dark", "light", "contrast", PseudoLanguage.Theme],
        [1280, 640]);

    [AvaloniaTheory]
    [MemberData(nameof(StatesAndThemes))]
    public async Task EveryStateCanBeDrawn(string state, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = await StartAsync();
        app.Names.Add(@"D:\Programs\Voices and more\Retrieval-based-Voice-Conversion-WebUI\RVC1006Nvidia");
        switch (state)
        {
            case "none":
                break;
            case "preparing":
                app.Changer.Show(VoiceChangingState.PreparingEngine);
                break;
            case "no-voices":
                app.Changer.Have();
                break;
            case "no-voice":
                app.Changer.Have(FakeVoiceChanging.Mia, FakeVoiceChanging.Robot);
                break;
            case "loading":
                app.Changer.Show(VoiceChangingState.Loading);
                break;
            case "ready" or "more" or "adding":
                app.Changer.Show(VoiceChangingState.Ready);
                break;
            case "not-allowed":
                app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.EngineNotAllowed);
                break;
            case "memory":
                app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.Memory);
                break;
            default:
                app.Changer.Show(VoiceChangingState.Off);
                break;
        }

        if (state == "microphone-off")
        {
            app.Changer.SetOn(true);
            app.Services.Audio.SetMicrophoneOn(false);
        }

        using var page = new MicrophoneDriver<VoiceChangerCard>(app, width, PlayerBarTests.Themes.Named(theme));
        var card = page.ViewModel.Changer;
        if (state == "more")
        {
            page.Open("ChangerExpander");
            page.Slider("PitchSlider").Value = -3;
        }
        else if (state == "adding")
        {
            card.Pick = _ => Task.FromResult<string?>(@"C:\Downloads");
            card.FindVoices = _ => [Fox, Owl];
            app.Dialogs.OnShow = _ => FAContentDialogResult.Primary;
            app.Changer.Copy = async (_, progress, cancellation) =>
            {
                progress!.Report(0.4);
                await Task.Delay(Timeout.Infinite, cancellation).ContinueWith(_ => { }, TaskScheduler.Default);
                return 0;
            };
            var adding = card.AddFolderCommand.ExecuteAsync(null);
            await TestApp.WaitUntilAsync(() => card.Added == 0.4);
            page.Draw($"changer-{state}-{width}-{theme}");
            card.CancelAddingCommand.Execute(null);
            await TestApp.WaitUntilAsync(() => adding.IsCompleted);
            return;
        }

        page.Draw($"changer-{state}-{width}-{theme}");
    }

    public static TheoryData<string, string, int> DialogsAndThemes => new MatrixTheoryData<string, string, int>(
        ["allow", "add-one", "add-taken", "add-many", "remove", "delete"], ["dark", "light", "contrast", PseudoLanguage.Theme], [1280, 640]);

    [AvaloniaTheory]
    [MemberData(nameof(DialogsAndThemes))]
    public async Task EveryDialogCanBeDrawn(string name, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app, width, PlayerBarTests.Themes.Named(theme));
        var many = Enumerable.Range(1, 12).Select(number => Fox with { Name = $"A voice from the folder of downloads {number}", Bytes = number * 40L << 20 }).ToImmutableArray();
        app.Names.AddRange([Engine, "Fox", "Mia", .. many.Reverse().Select(voice => voice.Name)]);
        app.Dialogs.Window = page.Window;
        app.Changer.Show(name == "allow" ? VoiceChangingState.NoEngine : VoiceChangingState.Ready);
        var card = page.ViewModel.Changer;
        card.Pick = _ => Task.FromResult<string?>(Engine);
        card.FindEngine = folder => folder;
        card.FindVoice = _ => name == "add-taken" ? Fox with { Name = "Mia" } : Fox;
        card.FindVoices = _ => many;

        var showing = name switch
        {
            "allow" => card.ChooseEngineCommand.ExecuteAsync(null),
            "add-many" => card.AddFolderCommand.ExecuteAsync(null),
            "remove" => card.RemoveEngineCommand.ExecuteAsync(null),
            "delete" => card.DeleteAsync(),
            _ => card.AddFileCommand.ExecuteAsync(null),
        };
        await TestApp.WaitUntilAsync(() => page.Window.GetVisualDescendants().OfType<FAContentDialog>().Any());
        SoundboardDriver.Settle();
        PlayerBarTests.Themes.Keep(TestApp.Capture(page.Window), $"changer-dialog-{name}-{width}-{theme}");
        var dialog = page.Window.GetVisualDescendants().OfType<FAContentDialog>().Single();

        // What does not fit can be scrolled to.
        if (dialog.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(viewer => viewer.Extent.Height > viewer.Viewport.Height + 1 && viewer.FindAncestorOfType<TextBox>() is null) is { } scroll)
        {
            scroll.ScrollToEnd();
            SoundboardDriver.Settle();
            PlayerBarTests.Themes.Keep(TestApp.Capture(page.Window), $"changer-dialog-{name}-{width}-{theme}-end");
        }

        dialog.Hide();
        await TestApp.WaitUntilAsync(() => showing.IsCompleted);
        Assert.Empty(app.Changer.Calls);
    }

    private static async Task<TestApp> StartAsync()
    {
        var app = new TestApp();
        await app.StartAsync();
        return app;
    }

    private static VoiceChangerCardViewModel CardOf(TestApp app)
    {
        var card = new VoiceChangerCardViewModel(app.Services);
        card.Open();
        return card;
    }

    private static void MakeProfile(TestApp app)
    {
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Changer, isOwn: true);
        profiles.Choose(id);
    }

    private static FAContentDialogResult Type(FAContentDialog dialog, string name)
    {
        BoxesOf(dialog)[0].Text = name;
        Dispatcher.UIThread.RunJobs();
        return FAContentDialogResult.Primary;
    }

    private static List<TextBox> BoxesOf(FAContentDialog dialog) => [.. ((Control)dialog.Content!).GetLogicalDescendants().OfType<TextBox>()];

    private static List<string?> TextsOf(FAContentDialog dialog) =>
        [.. ((Control)dialog.Content!).GetLogicalDescendants().OfType<TextBlock>().Where(text => text.IsVisible).Select(text => text.Text)];
}
