using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.Setup;
using SoundNation.App.Shell;
using SoundNation.App.ViewModels;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The setup in the window, used as a user would. Most of all: when a device, and above all the microphone, is open.
/// </summary>
public sealed class SetupPageTests
{
    [AvaloniaFact]
    public async Task GoingThroughWithoutTestingAnythingOpensAndSavesNothingUntilTheEnd()
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);

        Assert.Equal(SetupBench.Headphones.Name, bench.Setup.Me.Name);
        bench.Press("NextButton");
        bench.Answer("VoiceYes");
        Assert.Equal(SetupBench.Microphone.Name, bench.Setup.Microphone.Name);
        bench.Press("NextButton");
        Assert.Equal(SetupBench.CableInput.Name, bench.Setup.Others.Name);
        bench.Press("NextButton");

        Assert.False(bench.App.Engine.IsRunning);
        Assert.False(bench.App.Engine.WasMicrophoneOpened);
        Assert.Equal(new AppSettings().Audio, bench.App.Settings.Current.Audio);
        Assert.False(bench.App.Settings.Current.Setup.Completed);
        Assert.Equal(SetupBench.CableOutput.Name, bench.Find<TextBlock>("EndName").Text);
        Assert.Equal("Finish and turn on my microphone", bench.Find<Button>("FinishButton").Content);

        bench.Press("FinishButton");

        var audio = bench.App.Settings.Current.Audio;
        Assert.True(bench.App.Settings.Current.Setup.Completed);
        Assert.Equal(TestApp.Choose(SetupBench.Headphones), audio.Me);

        // Windows plays there too, so it goes along with a switch.
        Assert.True(audio.MeFollowsOutput);
        Assert.Equal(TestApp.Choose(SetupBench.CableInput), audio.Others);
        Assert.Equal(TestApp.Choose(SetupBench.Microphone), audio.Microphone);
        Assert.Equal(VoiceSourceChoice.Microphone, audio.VoiceSource);
        Assert.False(audio.MicrophoneMix.Muted);
        Assert.Null(bench.App.Services.Audio.Trial);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
        Assert.Single(bench.Window.GetVisualDescendants().OfType<SoundboardPage>());
    }

    [AvaloniaTheory]
    [InlineData("VoiceNo", "ForOthers")]
    [InlineData("VoiceNo", "OnlyForMe")]
    [InlineData("VoiceYes", "OnlyForMe")]
    public async Task WithoutBothAnswersTheMicrophoneStaysOffAndMuted(string voice, string who)
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer(voice);
        bench.Press("NextButton");
        bench.Answer(who);
        bench.Press("NextButton");
        Assert.Equal("Finish", bench.Find<Button>("FinishButton").Content);

        bench.Press("FinishButton");

        var audio = bench.App.Settings.Current.Audio;
        Assert.Equal(VoiceSourceChoice.None, audio.EffectiveVoiceSource);
        Assert.True(audio.MicrophoneMix.Muted);
        Assert.Equal(who == "ForOthers", audio.Others is not null);
        Assert.False(bench.App.Engine.WasMicrophoneOpened);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
        Assert.Equal(EndpointState.Running, bench.App.Services.Audio.GetStatus(EndpointRole.Me).State);
    }

    [AvaloniaFact]
    public async Task WhetherPeopleShouldHearTheUserIsNeverAnsweredForThem()
    {
        // Also when the microphone is on already.
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");

        Assert.False(bench.Find<RadioButton>("VoiceYes").IsChecked);
        Assert.False(bench.Find<RadioButton>("VoiceNo").IsChecked);
        Assert.False(bench.Find<Button>("NextButton").IsEffectivelyEnabled);
        Assert.False(bench.Find<Button>("MicrophoneTestButton").IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("back")]
    [InlineData("next")]
    [InlineData("skip")]
    [InlineData("answer no")]
    [InlineData("another microphone")]
    [InlineData("unplugged")]
    [InlineData("another page")]
    [InlineData("minimised")]
    [InlineData("hidden")]
    [InlineData("closed")]
    [InlineData("quit")]
    public async Task TheMicrophoneOpensMutedOnlyAfterTheButtonAndClosesWith(string ending)
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceYes");
        Assert.False(bench.App.Engine.WasMicrophoneOpened);

        bench.Press("MicrophoneTestButton");
        Assert.True(bench.App.Engine.IsMicrophoneOpen);
        Assert.True(bench.App.Engine.Configuration!.Others.IsNone);
        Assert.True(bench.App.Engine.Configuration.Me.IsNone);
        bench.App.Engine.Meters.Microphone.Update(0.4f, 480);
        bench.App.Services.Poll.Tick();
        Assert.Equal(0.4, bench.Setup.MicrophonePeak, 0.001);
        Assert.StartsWith("SoundNation hears your microphone.", bench.Setup.MicrophoneText, StringComparison.Ordinal);

        switch (ending)
        {
            case "button":
                bench.Press("MicrophoneTestButton");
                break;
            case "back":
                bench.Press("BackButton");
                break;
            case "next":
                bench.Press("NextButton");
                break;
            case "skip":
                bench.Press("SkipButton");
                break;
            case "answer no":
                bench.Answer("VoiceNo");
                break;
            case "another microphone":
                bench.Setup.Microphone.Chosen = bench.Setup.Microphone.Choices.Single(choice => choice.Id == SetupBench.HeadsetIn.Id);
                break;
            case "unplugged":
                await bench.ChangeDevicesAsync(SetupBench.Headphones, SetupBench.CableInput, SetupBench.CableOutput);
                break;
            case "another page":
                bench.App.Services.NavigateTo(AppPage.Settings);
                break;
            case "minimised":
                bench.Window.WindowState = WindowState.Minimized;
                break;
            case "hidden":
                bench.Window.Hide();
                break;
            case "closed":
                bench.Window.Close();
                break;
            case "quit":
                ((MainWindowViewModel)bench.Window.DataContext!).Dispose();
                break;
        }

        // At once, not when the UI thread gets round to it.
        Assert.False(bench.App.Engine.IsMicrophoneOpen);
        Dispatcher.UIThread.RunJobs();
        Assert.False(bench.App.Engine.IsMicrophoneOpen);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
        Assert.Null(bench.App.Services.Audio.Trial);
        Assert.Equal(VoiceSourceChoice.None, bench.App.Settings.Current.Audio.EffectiveVoiceSource);
        Assert.Null(bench.App.Settings.Current.Audio.Microphone);
        Assert.Equal(ending == "skip", bench.App.Settings.Current.Setup.Completed);
    }

    [AvaloniaFact]
    public async Task AWindowThatComesBackDoesNotOpenTheMicrophoneAgain()
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceYes");
        bench.Press("MicrophoneTestButton");

        bench.Window.Hide();
        bench.Window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.False(bench.App.Engine.IsMicrophoneOpen);
        Assert.Equal(SetupStep.Microphone, bench.Setup.Step);
        Assert.Equal("Turn on and test", bench.Find<Button>("MicrophoneTestButton").Content);
    }

    [AvaloniaTheory]
    [InlineData(EndpointProblem.AccessDenied, "Open privacy settings")]
    [InlineData(EndpointProblem.InUseExclusive, "Try again")]
    public async Task AMicrophoneThatDoesNotOpenSaysWhatHelps(EndpointProblem problem, string action)
    {
        using var bench = new SetupBench();
        bench.App.Engine.Problems[EndpointRole.Microphone] = problem;
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceYes");

        bench.Press("MicrophoneTestButton");

        Assert.Equal(action, bench.Setup.MicrophoneActionText);
        Assert.Equal(bench.App.Services.Audio.GetAdvice(EndpointRole.Microphone).Text, bench.Find<TextBlock>("MicrophoneText").Text);
    }

    [AvaloniaFact]
    public async Task SkippingAFirstSetupLeavesEverythingOff()
    {
        using var bench = new SetupBench(SetupBench.Done with { Setup = new() });
        await bench.ShowAsync(AppPage.Setup);

        bench.Press("SkipButton");

        var audio = bench.App.Settings.Current.Audio;
        Assert.True(bench.App.Settings.Current.Setup.Completed);
        Assert.Null(audio.Me);
        Assert.Null(audio.Others);
        Assert.Equal(VoiceSourceChoice.None, audio.EffectiveVoiceSource);
        Assert.False(bench.App.Engine.WasMicrophoneOpened);
        Assert.All(Enum.GetValues<EndpointRole>(), role => Assert.Equal(EndpointState.Off, bench.App.Services.Audio.GetStatus(role).State));
    }

    [AvaloniaTheory]
    [InlineData("skip")]
    [InlineData("another page")]
    public async Task ASetupThatIsRunAgainRestsTheDevicesAndGivesThemBack(string ending)
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Setup);
        Assert.False(bench.App.Engine.IsMicrophoneOpen);
        Assert.True(bench.App.Engine.Configuration!.Others.IsNone);
        bench.Press("NextButton");
        bench.Answer("VoiceNo");

        switch (ending)
        {
            case "skip":
                bench.Press("SkipButton");
                break;
            case "another page":
                bench.App.Services.NavigateTo(AppPage.Devices);
                break;
        }

        Assert.Equal(SetupBench.Done.Audio, bench.App.Settings.Current.Audio);
        Assert.Null(bench.App.Services.Audio.Trial);
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
        Assert.NotEqual(AppPage.Setup, ((MainWindowViewModel)bench.Window.DataContext!).Page);
    }

    [AvaloniaFact]
    public async Task ASetupThatIsRunAgainGoesOnRestingTheDevicesBehindAHiddenWindow()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceNo");

        bench.Window.Hide();
        Dispatcher.UIThread.RunJobs();
        Assert.False(bench.App.Engine.IsMicrophoneOpen);

        bench.Window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SetupStep.Microphone, bench.Setup.Step);
        Assert.False(bench.App.Engine.IsMicrophoneOpen);
        bench.Press("SkipButton");
        Assert.True(bench.App.Engine.IsMicrophoneHeard);
    }

    [AvaloniaFact]
    public async Task QuittingDuringASetupThatIsRunAgainOpensNoMicrophone()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Setup);
        var viewModel = (MainWindowViewModel)bench.Window.DataContext!;
        var host = new MainWindowHost(() => bench.Window, () => false, () => { });
        host.Quitting += (_, _) => bench.App.Services.Audio.Dispose();
        host.GetOrCreateWindow();
        var calls = bench.App.Engine.Calls.Count;

        bench.Window.Close();
        viewModel.Dispose();
        Dispatcher.UIThread.RunJobs();

        Assert.True(host.IsQuitting);
        Assert.False(bench.App.Engine.IsMicrophoneOpen);
        Assert.DoesNotContain(bench.App.Engine.Calls.Skip(calls), call => call.StartsWith("Configure", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task TheTestSoundOpensTheDeviceAndPlaysToTheUserOnly()
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);

        bench.Press("ChimeButton");
        await TestApp.WaitUntilAsync(() => bench.App.Engine.ActiveVoiceCount == 1);

        var voices = new VoiceInfo[48];
        bench.App.Engine.GetVoices(voices);
        Assert.Equal(AudioOutputs.Me, voices[0].PlayingOn);
        Assert.Equal(SetupBench.Headphones.Id, bench.App.Engine.Configuration!.Me.DeviceId);
        Assert.True(bench.App.Engine.Configuration.Others.IsNone);
        Assert.False(bench.App.Engine.WasMicrophoneOpened);
        Assert.StartsWith("Two notes are playing.", bench.Setup.ChimeText, StringComparison.Ordinal);

        // Another device is not opened just because it was chosen.
        bench.Setup.Me.Chosen = bench.Setup.Me.Choices.Single(choice => choice.Id == SetupBench.Speakers.Id);
        Dispatcher.UIThread.RunJobs();
        Assert.True(bench.App.Engine.Configuration.Me.IsNone);
        Assert.Equal(1, bench.App.Engine.Calls.Count(call => call == "Play"));
    }

    [AvaloniaFact]
    public async Task ACableIsNeverSuggestedForTheUserThemselves()
    {
        using var bench = new SetupBench();
        bench.App.Catalog.Devices =
        [
            SetupBench.Speakers,
            SetupBench.CableInput with { IsDefault = true },
            SetupBench.CableOutput with { IsDefault = true },
        ];
        await bench.ShowAsync(AppPage.Setup);

        Assert.False(bench.Setup.Me.HasDevice);
        Assert.False(bench.Setup.Microphone.HasDevice);
        Assert.False(bench.Find<Button>("NextButton").IsEffectivelyEnabled);
        Assert.False(bench.Find<Button>("ChimeButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task WithoutACableTheMakersPageOpensOnClickAndANewCableIsFound()
    {
        using var bench = new SetupBench();
        bench.App.Catalog.Devices = [SetupBench.Headphones, SetupBench.Microphone];
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceNo");
        bench.Press("NextButton");
        Assert.True(bench.Find<Border>("CableMissing").IsEffectivelyVisible);
        Assert.False(bench.Find<Button>("NextButton").IsEffectivelyEnabled);
        Assert.Empty(bench.App.Dialogs.Opened);

        bench.Press("CheckAgainButton");
        await TestApp.WaitUntilAsync(() => bench.Setup.CableText == "There is still no virtual cable on this PC.");
        bench.Press("MakerPageButton");
        Assert.Equal("https://vb-audio.com/Cable/", Assert.Single(bench.App.Dialogs.Opened).ToString());

        await bench.ChangeDevicesAsync(SetupBench.Headphones, SetupBench.Microphone, SetupBench.CableInput, SetupBench.CableOutput);
        Assert.False(bench.Find<Border>("CableMissing").IsEffectivelyVisible);
        Assert.Equal(SetupBench.CableInput.Name, bench.Setup.Others.Name);
        Assert.True(bench.Find<Button>("NextButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task DevicesThatCannotWorkTogetherStopTheSetupWithAReason()
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceYes");
        bench.Setup.Microphone.Chosen = bench.Setup.Microphone.Choices.Single(choice => choice.Id == SetupBench.CableOutput.Id);
        bench.Press("NextButton");
        Assert.Contains("feedback loop", bench.Setup.OthersProblem, StringComparison.Ordinal);
        Assert.False(bench.Find<Button>("NextButton").IsEffectivelyEnabled);

        // The same device for both sides.
        bench.Setup.Others.Chosen = bench.Setup.Others.Choices.Single(choice => choice.Id == SetupBench.Headphones.Id);
        Assert.Contains("for yourself in step 1", bench.Setup.OthersProblem, StringComparison.Ordinal);
        Assert.False(bench.Find<Button>("NextButton").IsEffectivelyEnabled);

        // Allowed, but the user is told.
        bench.Setup.Others.Chosen = bench.Setup.Others.Choices.Single(choice => choice.Id == SetupBench.Speakers.Id);
        Assert.Null(bench.Setup.OthersProblem);
        Assert.StartsWith("SoundNation does not know this as a virtual cable.", bench.Setup.OthersNote, StringComparison.Ordinal);
        Assert.True(bench.Find<Button>("NextButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task ASavedDeviceThatIsNotConnectedStaysChosen()
    {
        using var bench = new SetupBench(SetupBench.Done);
        bench.App.Catalog.Devices =
            [SetupBench.Speakers with { IsDefault = true }, SetupBench.CableInput, SetupBench.CableOutput, SetupBench.Microphone];
        await bench.ShowAsync(AppPage.Setup);
        Assert.Equal(SetupBench.Headphones.Name + " (not connected)", bench.Setup.Me.Chosen!.Name);
        Assert.False(bench.Find<Button>("ChimeButton").IsEffectivelyEnabled);
        Assert.Contains("is not connected", bench.Setup.MeNote, StringComparison.Ordinal);

        bench.Press("NextButton");
        bench.Answer("VoiceNo");
        bench.Press("NextButton");
        bench.Press("NextButton");
        bench.Press("FinishButton");

        Assert.Equal(TestApp.Choose(SetupBench.Headphones), bench.App.Settings.Current.Audio.Me);
        Assert.Equal(VoiceSourceChoice.None, bench.App.Settings.Current.Audio.EffectiveVoiceSource);
        Assert.True(bench.App.Settings.Current.Audio.MicrophoneMix.Muted);
    }

    [AvaloniaFact]
    public async Task WhetherSoundsFollowTheOutputIsFoundOnceAlsoIfTheSaveIsMadeLater()
    {
        using var bench = new SetupBench();
        await GoToFinishAsync(bench);
        var hold = bench.App.Store.HoldSaves = new();
        bench.App.Settings.Save(settings => settings with { LowImpactMode = true });

        bench.Press("FinishButton");
        bench.App.Services.Outputs.Dispose();
        bench.App.Catalog.Devices = [.. bench.App.Catalog.Devices.Select(device => device with { IsDefault = device.Id == SetupBench.Speakers.Id })];
        await bench.App.Services.Devices.Load();
        bench.App.Store.HoldSaves = null;
        hold.SetResult();
        await bench.App.Settings.FlushAsync();

        Assert.True(bench.App.Settings.Current.Audio.MeFollowsOutput);
        Assert.True(bench.App.Store.Stored.Audio.MeFollowsOutput);
    }

    [AvaloniaFact]
    public async Task TheTestOfTheCableOpensOnlyTheDeviceForOthersAndOnlyWhileItRuns()
    {
        using var bench = new SetupBench();
        await GoToFinishAsync(bench);
        Assert.False(bench.App.Engine.IsRunning);

        bench.Press("StartCheckButton");
        var check = Assert.Single(bench.Checks);
        Assert.Equal(SetupBench.CableInput, check.Others);
        Assert.Null(check.ChosenEnd);
        Assert.Equal(SetupBench.CableInput.Id, bench.App.Engine.Configuration!.Others.DeviceId);
        Assert.True(bench.App.Engine.Configuration.Me.IsNone);
        Assert.False(bench.App.Engine.WasMicrophoneOpened);

        bench.EndCheck(CableRouteOutcome.Heard);
        Assert.True(bench.Setup.Check.IsHeard);
        Assert.True(bench.App.Engine.Configuration.Others.IsNone);
        Assert.Null(bench.App.Services.Audio.Trial);
    }

    [AvaloniaTheory]
    [InlineData("BackButton")]
    [InlineData("SkipButton")]
    [InlineData("FinishButton")]
    [InlineData("CancelCheckButton")]
    public async Task EveryWayOutEndsTheTestOfTheCable(string button)
    {
        using var bench = new SetupBench();
        await GoToFinishAsync(bench);
        bench.Press("StartCheckButton");

        bench.Press(button);

        Assert.True(bench.Checks[0].Token.IsCancellationRequested);
        Assert.Null(bench.App.Services.Audio.Trial);
        Assert.Equal(button == "FinishButton", bench.App.Engine.WasMicrophoneOpened);
    }

    [AvaloniaFact]
    public async Task EveryStepCanBeUsedWithAKeyboardAndAScreenReader()
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Setup);
        for (var step = SetupStep.Me; step <= SetupStep.Finish; step++)
        {
            Assert.Equal(step, bench.Setup.Step);
            if (step != SetupStep.Me)
            {
                // Not a button, which a second press of Enter would press.
                Assert.Same(bench.Find<TextBlock>("TitleText"), bench.Window.FocusManager!.GetFocusedElement());
            }

            if (step == SetupStep.Microphone)
            {
                bench.Answer("VoiceYes");
            }

            var page = bench.Window.GetVisualDescendants().OfType<SetupPage>().Single();
            foreach (var control in page.GetVisualDescendants().OfType<Control>())
            {
                if (control is { Focusable: true, IsEffectivelyVisible: true, TemplatedParent: null })
                {
                    Assert.False(
                        string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(control).GetName()),
                        $"{control.GetType().Name} {control.Name} in step {step} has no name.");
                }
            }

            if (step != SetupStep.Finish)
            {
                bench.Press("NextButton");
            }
        }
    }

    private static async Task GoToFinishAsync(SetupBench bench)
    {
        await bench.ShowAsync(AppPage.Setup);
        bench.Press("NextButton");
        bench.Answer("VoiceYes");
        bench.Press("NextButton");
        bench.Press("NextButton");
    }
}
