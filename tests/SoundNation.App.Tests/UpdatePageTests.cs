using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Settings;
using SoundNation.App.Updates;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Core.Settings;
using SoundNation.Core.Tests.Updates;
using SoundNation.Core.Updates;

namespace SoundNation.App.Tests;

/// <summary>
/// What the user sees and answers about updates: in the setup, in the status strip and on the Settings page. The
/// updater is the real one, without a network and an installer.
/// </summary>
public sealed class UpdatePageTests
{
    private const string Question = "May SoundNation look for updates? By itself, it uses the internet for nothing else.";

    [AvaloniaTheory]
    [InlineData(null, UpdateMode.Notify)]
    [InlineData("UpdateOnQuitAnswer", UpdateMode.Automatic)]
    [InlineData("NoUpdatesAnswer", UpdateMode.Off)]
    public async Task TheLastStepOfTheSetupAsksAndTellMeIsPreselected(string? answer, UpdateMode expected)
    {
        using var bench = new SetupBench(updates: new());
        await bench.ShowAsync(AppPage.Setup);
        GoToLastStep(bench);
        Assert.Equal(Question, bench.Find<TextBlock>("UpdateQuestion").Text);
        Assert.True(bench.Find<TextBlock>("UpdateQuestion").IsEffectivelyVisible);
        Assert.True(bench.Find<RadioButton>("TellOfUpdatesAnswer").IsChecked);
        Assert.Null(bench.App.Settings.Current.Updates.Mode);
        if (answer is not null)
        {
            bench.Answer(answer);
        }

        bench.Press("FinishButton");

        Assert.Equal(expected, bench.App.Settings.Current.Updates.Mode);
        Assert.NotEqual(Question, Strip(bench).Text);
    }

    [AvaloniaFact]
    public async Task ASetupThatWasSkippedLeavesTheQuestionToTheStatusStrip()
    {
        using var bench = new SetupBench(updates: new());
        await bench.ShowAsync(AppPage.Setup);
        Assert.NotEqual(Question, Strip(bench).Text);

        bench.Press("SkipButton");

        Assert.Null(bench.App.Settings.Current.Updates.Mode);
        Assert.Equal(Question, Strip(bench).Text);
        Assert.Equal(("Yes", "No"), (Strip(bench).ActionText, Strip(bench).OtherActionText));
        Assert.False(Strip(bench).IsWarning);
    }

    [AvaloniaTheory]
    [InlineData("StatusAction", UpdateMode.Notify)]
    [InlineData("StatusOtherAction", UpdateMode.Off)]
    public async Task TheStripTakesTheAnswer(string button, UpdateMode expected)
    {
        using var bench = new SetupBench(SetupBench.Done, new());
        await bench.ShowAsync(AppPage.Soundboard);

        bench.Press(button);

        Assert.Equal(expected, bench.App.Settings.Current.Updates.Mode);
        Assert.False(Strip(bench).IsVisible);
        Assert.False(bench.Find<Button>("StatusOtherAction").IsVisible);
    }

    [AvaloniaFact]
    public async Task PuttingTheQuestionAwayIsNotAnAnswer()
    {
        using var bench = new SetupBench(SetupBench.Done, new());
        await bench.ShowAsync(AppPage.Soundboard);

        bench.Press("StatusDismiss");

        Assert.False(Strip(bench).IsVisible);
        Assert.Null(bench.App.Settings.Current.Updates.Mode);
    }

    [AvaloniaTheory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ACopyWithoutUpdatesAndSettingsThatCouldNotBeOpenedAskNothing(bool canUpdate, bool canOpenSettings)
    {
        var problem = canOpenSettings ? SettingsLoadProblem.None : SettingsLoadProblem.NotOpened;
        using var app = new TestApp(loadProblem: problem, updates: canUpdate ? new() : null);
        app.Settings.Save(settings => settings with { Setup = new() { Completed = true } });
        using var strip = new StatusStripViewModel(app.Services);

        Assert.NotEqual(Question, strip.Text);
    }

    [AvaloniaFact]
    public async Task InTellMeModeTheStripOffersTheDownloadAndThenSaysWhenItIsInstalled()
    {
        using var bench = new SetupBench(With(UpdateMode.Notify), new FakeUpdateService().WithUpdate("0.0.2"));
        await bench.ShowAsync(AppPage.Soundboard);
        bench.App.Updates!.CheckNow();
        await TestApp.WaitUntilAsync(() => Strip(bench).Text == "Version 0.0.2 is available.");

        bench.Press("StatusAction");

        await TestApp.WaitUntilAsync(() => Strip(bench).Text == "Version 0.0.2 is installed when you quit.");
        Assert.Null(Strip(bench).ActionText);
        Assert.Empty(bench.App.Dialogs.Shown);
    }

    [AvaloniaFact]
    public async Task AVersionThatWasPutAwayStaysAwayUntilThereIsANewerOne()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        using var bench = new SetupBench(With(UpdateMode.Notify), service);
        await bench.ShowAsync(AppPage.Soundboard);
        bench.App.Updates!.CheckNow();
        await TestApp.WaitUntilAsync(() => Strip(bench).IsVisible);

        bench.Press("StatusDismiss");
        Assert.False(Strip(bench).IsVisible);

        // Also at the next start.
        Assert.Equal("0.0.2", bench.App.Settings.Current.Updates.HiddenVersion);
        using (var nextStart = new StatusStripViewModel(bench.App.Services))
        {
            Assert.False(nextStart.IsVisible);
        }

        service.WithUpdate("0.0.3");
        bench.App.Updates.CheckNow();
        await TestApp.WaitUntilAsync(() => Strip(bench).Text == "Version 0.0.3 is available.");
    }

    [AvaloniaFact]
    public async Task WithUpdatesOffOnlyTheCardTellsWhatAManualCheckFound()
    {
        using var bench = new SetupBench(With(UpdateMode.Off), new FakeUpdateService().WithUpdate("0.0.2"));
        await bench.ShowAsync(AppPage.Settings);
        Assert.Equal("SoundNation has not looked for updates yet.", bench.Find<TextBlock>("UpdateCheckText").Text);

        bench.Press("CheckNowButton");
        await TestApp.WaitUntilAsync(() => bench.Find<TextBlock>("UpdateLine").Text == "Version 0.0.2 is available.");
        Assert.False(Strip(bench).IsVisible);
        Assert.True(bench.Find<TextBlock>("UpdateLastCheckText").IsEffectivelyVisible);

        bench.Press("DownloadButton");
        await TestApp.WaitUntilAsync(() => bench.Find<TextBlock>("UpdateLine").Text == "Version 0.0.2 is installed when you quit.");
        Assert.False(bench.Find<Button>("DownloadButton").IsVisible);
        Assert.Equal(UpdateMode.Off, bench.App.Settings.Current.Updates.Mode);
    }

    [AvaloniaFact]
    public async Task TheCardShowsACheckAndADownloadAsTheyRun()
    {
        var found = new TaskCompletionSource<AvailableUpdate?>();
        var service = new FakeUpdateService { OnCheck = _ => found.Task };
        service.OnDownload = async (_, progress, token) =>
        {
            progress!.Report(40);
            await Task.Delay(Timeout.Infinite, token);
        };
        using var bench = new SetupBench(With(UpdateMode.Notify), service);
        await bench.ShowAsync(AppPage.Settings);

        bench.Press("CheckNowButton");
        await TestApp.WaitUntilAsync(() => bench.Find<TextBlock>("UpdateCheckText").Text == "Looking for updates...");
        Assert.False(bench.Find<Button>("CheckNowButton").IsEffectivelyEnabled);

        found.SetResult(new("0.0.2", IsDowngrade: false));
        await TestApp.WaitUntilAsync(() => bench.Find<Button>("DownloadButton").IsVisible);
        bench.Press("DownloadButton");
        await TestApp.WaitUntilAsync(() => bench.Find<ProgressBar>("UpdateDownloadBar") is { IsVisible: true, Value: 40 });
        Assert.Equal("Version 0.0.2 is being downloaded.", bench.Find<TextBlock>("UpdateLine").Text);
        Assert.False(bench.Find<Button>("DownloadButton").IsVisible);
    }

    [AvaloniaFact]
    public async Task ACheckThatFindsNothingAndOneThatFailsSaySo()
    {
        var service = new FakeUpdateService();
        using var bench = new SetupBench(With(UpdateMode.Notify), service);
        await bench.ShowAsync(AppPage.Settings);
        bench.Press("CheckNowButton");
        await TestApp.WaitUntilAsync(() => bench.Find<TextBlock>("UpdateCheckText").Text == "SoundNation is up to date.");

        service.OnCheck = _ => throw new HttpRequestException("No connection.");
        bench.Press("CheckNowButton");
        await TestApp.WaitUntilAsync(() => bench.Find<TextBlock>("UpdateCheckText").Text == "The last check failed. Are you connected to the internet?");
        Assert.False(Strip(bench).IsVisible);
    }

    [AvaloniaFact]
    public async Task TheListsShowAndSaveTheChoices()
    {
        using var bench = new SetupBench(SetupBench.Done, new());
        await bench.ShowAsync(AppPage.Settings);
        var card = ((SettingsPageViewModel)bench.Page).Updates;
        Assert.Null(bench.Find<ComboBox>("UpdateModeBox").SelectedItem);
        Assert.Equal(UpdateChannel.Stable, card.Channel!.Value);

        bench.Find<ComboBox>("UpdateModeBox").SelectedItem = card.Modes[2];
        bench.Find<ComboBox>("UpdateChannelBox").SelectedItem = card.Channels[1];
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((UpdateMode.Automatic, UpdateChannel.Beta), (bench.App.Settings.Current.Updates.Mode, bench.App.Settings.Current.Updates.Channel));
        Assert.Equal(card.Modes[2], bench.Find<ComboBox>("UpdateModeBox").SelectedItem);

        // An answer in the strip shows here too, and showing it changes nothing else.
        bench.App.Settings.Save(settings => settings with { Updates = new() { Mode = UpdateMode.Off } });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(card.Modes[0], bench.Find<ComboBox>("UpdateModeBox").SelectedItem);
        Assert.Null(bench.App.Settings.Current.Updates.Channel);
    }

    [AvaloniaFact]
    public async Task ACopyThatDoesNotUpdateItselfSaysWhereNewVersionsAre()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);

        Assert.True(bench.Find<TextBlock>("NoUpdatesText").IsEffectivelyVisible);
        Assert.False(bench.Find<ComboBox>("UpdateModeBox").IsEffectivelyVisible);
        bench.Press("ReleasesButton");
        Assert.Equal("https://github.com/IssaNation/SoundNation/releases", Assert.Single(bench.App.Dialogs.Opened).AbsoluteUri);
    }

    [Theory]
    [InlineData("0.2.0", "0.1.0", true, "Version 0.2.0, which you have, is no longer offered. You can go back to version 0.1.0.")]
    [InlineData("0.2.0-beta.2", "0.1.0", true, "Version 0.1.0 is the newest stable version. You have a later beta version, 0.2.0-beta.2.")]
    [InlineData("0.2.0-beta.2", "0.2.0-beta.1", true, "Version 0.2.0-beta.2, which you have, is no longer offered. You can go back to version 0.2.0-beta.1.")]
    [InlineData("0.2.0", "0.3.0", false, "Version 0.3.0 is available.")]
    public void GoingBackSaysWhy(string current, string offered, bool isDowngrade, string expected)
    {
        Assert.Equal(expected, UpdateText.Available(new(offered, isDowngrade), current));
    }

    private static AppSettings With(UpdateMode mode) => SetupBench.Done with { Updates = new() { Mode = mode } };

    private static StatusStripViewModel Strip(SetupBench bench)
    {
        Dispatcher.UIThread.RunJobs();
        return ((MainWindowViewModel)bench.Window.DataContext!).StatusStrip;
    }

    private static void GoToLastStep(SetupBench bench)
    {
        bench.Press("NextButton");
        bench.Answer("VoiceNo");
        bench.Press("NextButton");
        bench.Press("NextButton");
    }
}
