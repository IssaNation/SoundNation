using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;

namespace SoundNation.App.Tests;

public sealed class DeviceTests
{
    [AvaloniaFact]
    public async Task TheListsAreReadOnceAPageAsksAndThenFollow()
    {
        using var app = new TestApp();
        app.Catalog.RaiseDevicesChanged();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, app.Catalog.EnumerateCalls);

        await app.Services.Devices.Load();
        Assert.Equal([TestApp.Headphones, TestApp.Cable], app.Services.Devices.Playback);
        Assert.Equal([TestApp.Microphone], app.Services.Devices.Recording);

        app.Catalog.Devices = [TestApp.Headphones];
        app.Catalog.RaiseDevicesChanged();
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => app.Services.Devices.Playback.Count == 1);
        Assert.Empty(app.Services.Devices.Recording);
        Assert.Equal(2, app.Catalog.EnumerateCalls);
    }

    [AvaloniaFact]
    public async Task AChosenDeviceThatIsGoneStaysInTheList()
    {
        using var app = new TestApp();
        app.Catalog.Devices = [TestApp.Headphones];
        await app.Services.Devices.Load();

        var choices = app.Services.Devices.GetChoices(EndpointRole.Others);
        var chosen = app.Services.Devices.GetChosen(EndpointRole.Others);

        Assert.Equal(["None", "Headphones", "CABLE Input (not connected)"], choices.Select(choice => choice.Name));
        Assert.True(chosen.IsMissing);
        Assert.Equal(TestApp.Cable.Id, chosen.Id);
    }

    [AvaloniaFact]
    public async Task ChoosingOnThePageChangesTheEngineAndRefreshingDoesNot()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var page = new DevicesPageViewModel(app.Services);
        page.OnNavigatedTo();
        await app.Services.Devices.Load();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Headphones", page.Me.Chosen!.Name);
        Assert.Equal("You hear sounds on Headphones.", page.Me.Status!.Text);

        page.Me.Chosen = page.Me.Choices.Single(choice => choice.Id == TestApp.Cable.Id);
        Assert.Equal(TestApp.Cable.Id, app.Engine.Configuration!.Me.DeviceId);

        // A list sets nothing chosen while its lines change. That is not the user's choice of no device.
        page.Me.Chosen = null;
        app.Catalog.Devices = [TestApp.Headphones];
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => app.Services.Devices.Playback.Count == 1);
        Assert.Equal(TestApp.Cable.Id, app.Settings.Current.Audio.Me!.DeviceId);

        page.Me.Chosen = page.Me.Choices[0];
        Assert.Null(app.Settings.Current.Audio.Me);
        Assert.True(app.Engine.Configuration!.Me.IsNone);
        page.OnNavigatedFrom();
    }

    [Fact]
    public void EveryProblemHasASentence()
    {
        foreach (var role in Enum.GetValues<EndpointRole>())
        {
            foreach (var problem in Enum.GetValues<EndpointProblem>())
            {
                var advice = EndpointAdvice.For(new() { Role = role, Problem = problem, State = EndpointState.Waiting, DeviceName = "Desk Microphone" });

                Assert.EndsWith(".", advice.Text, StringComparison.Ordinal);
                Assert.Equal(advice.Action != EndpointAction.None, advice.ActionText is not null);
                if (problem is EndpointProblem.FeedbackUnchecked or EndpointProblem.SameAsOthers or EndpointProblem.FeedbackLoop)
                {
                    Assert.Equal(Severity.Warning, advice.Severity);
                    Assert.NotNull(advice.ActionText);
                }
            }
        }
    }

    [Fact]
    public void AHeadsetThatIsOffIsNoAlarmButAMissingCableIs()
    {
        Assert.Equal(Severity.Information, EndpointAdvice.For(new() { Role = EndpointRole.Me, Problem = EndpointProblem.NotPresent }).Severity);
        Assert.Equal(Severity.Warning, EndpointAdvice.For(new() { Role = EndpointRole.Others, Problem = EndpointProblem.NotPresent }).Severity);
    }

    [AvaloniaFact]
    public void TheActionsDoWhatTheySay()
    {
        using var app = new TestApp();

        app.Services.Do(EndpointRole.Others, EndpointAction.Retry);
        app.Services.Do(EndpointRole.Microphone, EndpointAction.OpenPrivacySettings);

        Assert.Contains("Retry Others", app.Engine.Calls);
        Assert.Equal("ms-settings:privacy-microphone", Assert.Single(app.Dialogs.Opened).ToString());
    }

    [AvaloniaFact]
    public void AllowingAFeedbackPairHoldsForThisPair()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();

        app.Services.Audio.AllowFeedbackPair();

        Assert.Equal(new(TestApp.Microphone.Id, TestApp.Cable.Id), app.Engine.Configuration!.AllowMicrophoneFromOthersDevice);
    }
}
