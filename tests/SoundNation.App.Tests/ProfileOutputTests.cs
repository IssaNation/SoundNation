using System.Collections.Immutable;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Settings;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Tests;

/// <summary>
/// The output that goes to the device of a profile and back. The rules themselves are tested in <c>ProfileOutputStepTests</c>.
/// </summary>
public sealed class ProfileOutputTests
{
    private static readonly AudioDeviceInfo Headphones = TestApp.Headphones;
    private static readonly AudioDeviceInfo Speakers = Render("Speakers");
    private static readonly AudioDeviceInfo Headset = Render("Headset");
    private static readonly AudioDeviceInfo Monitor = Render("Monitor");

    // Which of the two follow the main output, or are on the speakers on their own.
    public static TheoryData<bool, bool> Together => new() { { true, true }, { true, false }, { false, true }, { false, false } };

    private static AppSettings WithProfiles { get; } = TestApp.SetUp with
    {
        Profiles = new()
        {
            Items =
            [
                new() { Id = "a", Name = "Secret A", Programs = ["a.exe"], PlayOn = TestApp.Choose(Headset) },
                new() { Id = "b", Name = "Secret B", Programs = ["b.exe"], PlayOn = TestApp.Choose(Monitor) },
                new() { Id = "none", Name = "Secret C", Programs = ["c.exe"] },
            ],
        },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Together))]
    public async Task AProfileTakesAlongWhatIsTogetherAndBringsItBack(bool areCallsTogether, bool isHearingTogether)
    {
        using var app = await StartAsync(areCallsTogether, isHearingTogether);
        var before = State(app);

        await ChooseAsync(app, "a");
        Assert.Equal((Headset.Id, areCallsTogether ? Headset.Id : Speakers.Id, isHearingTogether ? Headset.Id : Speakers.Id), State(app));
        Assert.Equal("Your output is Headset now, because a profile plays there.", app.Services.Notices.Text);
        Assert.Equal(new() { Before = Headphones.Id, To = Headset.Id, Calls = areCallsTogether, Hearing = isHearingTogether }, app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, "b");
        Assert.Equal((Monitor.Id, areCallsTogether ? Monitor.Id : Speakers.Id, isHearingTogether ? Monitor.Id : Speakers.Id), State(app));

        await ChooseAsync(app, null);
        Assert.Equal(before, State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
        Assert.Equal("Your output is Headphones again.", app.Services.Notices.Text);
        Assert.Equal(3, app.WindowsOutput.Changes.Count);
        Assert.Equal(3, app.LogLines.Count(line => line.Contains("Output of a profile", StringComparison.Ordinal)));
        Assert.DoesNotContain(app.LogLines, line => line.Contains("Secret", StringComparison.Ordinal) || line.Contains("Headset", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task AProfileWithoutADeviceTakesBackWhatTheOneBeforeDid()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "none");
        Assert.Empty(app.WindowsOutput.Changes);

        await ChooseAsync(app, "a");
        await ChooseAsync(app, "none");
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task ADeviceThatIsInUseAlreadyIsNotLeftAfterwards()
    {
        using var app = await StartAsync();
        app.Services.Profiles.SetPlayOn("a", TestApp.Choose(Headphones));
        await ChooseAsync(app, "a");
        await ChooseAsync(app, null);
        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Equal(Headphones.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task AnotherDeviceForTheProfileThatIsOnActsAtOnce()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "none");

        app.Services.Profiles.SetPlayOn("none", TestApp.Choose(Headset));
        await SettleAsync(app);
        Assert.Equal((Headset.Id, Headset.Id, Headset.Id), State(app));

        app.Services.Profiles.SetPlayOn("none", TestApp.Choose(Monitor));
        await SettleAsync(app);
        Assert.Equal((Monitor.Id, Monitor.Id, Monitor.Id), State(app));

        // One that is not on.
        app.Services.Profiles.SetPlayOn("a", TestApp.Choose(Speakers));
        await SettleAsync(app);
        Assert.Equal(Monitor.Id, app.WindowsOutput.Main);

        app.Services.Profiles.SetPlayOn("none", null);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheUserChoosesMeanwhileStays(bool isInWindows)
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");

        await SwitchByHandAsync(app, Speakers, isInWindows);
        Assert.Null(app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal(Speakers.Id, app.WindowsOutput.Main);
        Assert.Equal(2, app.WindowsOutput.Changes.Count);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheProfilesDeviceChosenAgainByTheUserStaysToo(bool isInWindows)
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await SwitchByHandAsync(app, Speakers, isInWindows);
        await SwitchByHandAsync(app, Headset, isInWindows);

        await ChooseAsync(app, null);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task TheNextProfileComesBackToWhatTheUserChoseMeanwhile()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await SwitchByHandAsync(app, Speakers, isInWindows: true);
        await ChooseAsync(app, "b");
        Assert.Equal(Monitor.Id, app.WindowsOutput.Main);
        await ChooseAsync(app, null);
        Assert.Equal(Speakers.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task ADeviceThatIsGoneIsNotSwitchedToAlsoNotLater()
    {
        using var app = await StartAsync();
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, TestApp.Microphone);

        await ChooseAsync(app, "a");
        Assert.Null(app.Settings.Current.Profiles.Output);
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, Headset, TestApp.Microphone);
        await SettleAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Contains(app.LogLines, line => line.Contains("the device of the profile cannot be used now", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ADeviceThatOthersHearIsNotSwitchedTo()
    {
        using var app = await StartAsync();
        app.Services.Audio.SelectDevice(EndpointRole.Others, Headset);

        await ChooseAsync(app, "a");
        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task ADeviceThatOthersHearByTheTimeItIsNotedIsNotSwitchedTo()
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        app.Services.Audio.SelectDevice(EndpointRole.Others, Headset);
        Release(app, hold);
        await SettleAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task TheDeviceThatTheProfilePlaysToCanGoAndComeBack()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");

        // Windows moves by itself, there and back.
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, TestApp.Microphone);
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset with { IsDefault = true }, TestApp.Microphone);
        Assert.NotNull(app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    [AvaloniaFact]
    public async Task IfTheProfilesDeviceIsGoneAtTheEndWhatTheUserHearsStillComesBack()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, TestApp.Microphone);

        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task IfTheDeviceBeforeIsGoneTheSoundStaysWhereItIs()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true }, TestApp.Microphone);

        await ChooseAsync(app, null);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.Single(app.WindowsOutput.Changes);
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task ARefusalIsToldAndNothingIsTakenBack()
    {
        using var app = await StartAsync();
        app.WindowsOutput.Refuses = true;
        await ChooseAsync(app, "a");
        Assert.Equal("Windows did not switch to Headset. You can choose the output in the sound settings of Windows.", app.Services.Notices.Text);
        Assert.Null(app.Settings.Current.Profiles.Output);

        app.WindowsOutput.Refuses = false;
        await ChooseAsync(app, null);
        Assert.Single(app.WindowsOutput.Changes);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    [AvaloniaFact]
    public async Task ARefusalBetweenTwoProfilesStillComesBack()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        app.WindowsOutput.Refuses = true;
        await ChooseAsync(app, "b");
        Assert.Equal((Headset.Id, Headset.Id, Headset.Id), State(app));

        app.WindowsOutput.Refuses = false;
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task ARefusalToGoBackIsMadeGoodByTheNextProfile()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        app.WindowsOutput.Refuses = true;
        await ChooseAsync(app, null);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.Equal("Windows did not switch to Headphones. You can choose the output in the sound settings of Windows.", app.Services.Notices.Text);

        // Not tried again by itself.
        app.WindowsOutput.Refuses = false;
        await SettleAsync(app);
        Assert.Equal(2, app.WindowsOutput.Changes.Count);

        await ChooseAsync(app, "b");
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    [AvaloniaFact]
    public async Task ASwitchDoneOnlyForCallsIsTakenBack()
    {
        using var app = await StartAsync();
        app.WindowsOutput.Refuses = true;
        app.WindowsOutput.AfterChange = now => now with { Communications = Headset.Id };
        await ChooseAsync(app, "a");
        Assert.Equal("Windows did not move all sound to Headset. You can choose the output in the sound settings of Windows.", app.Services.Notices.Text);
        Assert.NotNull(app.Settings.Current.Profiles.Output);

        app.WindowsOutput.Refuses = false;
        app.WindowsOutput.AfterChange = null;
        app.WindowsOutput.Communications = Headset.Id;
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, false, true), app.WindowsOutput.Changes[^1]);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    // Windows takes back the main output and not that for calls.
    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("b")]
    [InlineData("back")]
    public async Task WhatDidNotComeBackDoesSoWithTheNextProfileOrAtTheNextStart(string? next)
    {
        using var app = await StartAsync();
        app.Services.Profiles.SetPlayOn("none", TestApp.Choose(Headphones));
        await ChooseAsync(app, "a");
        app.WindowsOutput.AfterChange = now => now with { Communications = Headset.Id };
        await ChooseAsync(app, null);
        app.WindowsOutput.AfterChange = null;
        app.WindowsOutput.Communications = Headset.Id;
        Assert.Equal((Headphones.Id, Headset.Id, Headphones.Id), State(app));
        Assert.Equal(new() { Before = Headphones.Id, To = Headset.Id, Calls = true, Hearing = true }, app.Settings.Current.Profiles.Output);

        if (next is null)
        {
            await app.Settings.FlushAsync();
            app.Quit();
            using var again = await StartAsync(settings: app.Store.Stored, devices: app.Catalog.Devices);
            await SettleAsync(again);
            AssertIsBack(again);
            return;
        }

        await ChooseAsync(app, next == "back" ? "none" : next);
        if (next == "b")
        {
            Assert.Equal((Monitor.Id, Monitor.Id, Monitor.Id), State(app));
            await ChooseAsync(app, null);
        }

        AssertIsBack(app);

        static void AssertIsBack(TestApp app)
        {
            Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
            Assert.Null(app.Settings.Current.Profiles.Output);
        }
    }

    [AvaloniaFact]
    public async Task IfWindowsDoesNotSayWhatItHasTheNoteStays()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        app.WindowsOutput.IsSilent = true;
        await ChooseAsync(app, null);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.NotNull(app.Settings.Current.Profiles.Output);

        // The next change of the devices is the next chance.
        app.WindowsOutput.IsSilent = false;
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Main == Headphones.Id);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    [AvaloniaFact]
    public async Task WhatCannotBeNotedIsNotSwitched()
    {
        using var app = await StartAsync();
        app.Store.FailWith = new IOException("full");
        await ChooseAsync(app, "a");

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Null(app.Settings.Current.Profiles.Output);
        Assert.Equal(
            "Your output did not switch to Headset for the profile, because SoundNation could not save which one it was before.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task WindowsIsAskedOnlyAfterTheNoteIsOnTheDisk()
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);

        // Off and on again: the same note once more, and still not saved.
        app.Services.Profiles.Choose(null);
        app.Services.Profiles.Choose("a");
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(app.WindowsOutput.Changes);

        Release(app, hold);
        await SettleAsync(app);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.Equal(Headset.Id, app.Store.Stored.Profiles.Output?.To);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChoiceWhileTheNoteIsSavedCountsMore(bool isInWindows)
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        if (isInWindows)
        {
            app.WindowsOutput.Change(Speakers.Id, main: true, communications: true);
        }
        else
        {
            app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        }

        Release(app, hold);
        await SettleAsync(app);
        Assert.Equal([Speakers.Id], app.WindowsOutput.Changes.Select(change => change.Id));
        Assert.Null(app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal(Speakers.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task AChoiceInWindowsBeforeTheProfileKnowsWhatIsThereCountsMore()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.HoldRead = new();
        app.Services.Profiles.Choose("a");
        app.WindowsOutput.Change(Speakers.Id, main: true, communications: true);
        await TestApp.WaitUntilAsync(() => app.Services.Outputs.CurrentId == Speakers.Id);
        app.WindowsOutput.HoldRead = null;
        hold.SetResult();
        await SettleAsync(app);
        Assert.Equal(Speakers.Id, app.WindowsOutput.Main);
        Assert.Null(app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal(Speakers.Id, app.WindowsOutput.Main);
        await ChooseAsync(app, "a");
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task CallsThatGetADeviceOfTheirOwnWhileTheNoteIsSavedStayThere()
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        app.WindowsOutput.Change(Speakers.Id, main: false, communications: true);
        Release(app, hold);
        await SettleAsync(app);
        Assert.Equal((Headset.Id, Speakers.Id, Headset.Id), State(app));
        Assert.Equal(new() { Before = Headphones.Id, To = Headset.Id, Calls = false, Hearing = true }, app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Speakers.Id, Headphones.Id), State(app));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileTheSetupTriesDevicesTheOutputWaits(bool isStillOn)
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        app.Services.Audio.Trial = app.Settings.Current.Audio;
        Release(app, hold);
        await SettleAsync(app);
        Assert.Empty(app.WindowsOutput.Changes);

        if (!isStillOn)
        {
            await ChooseAsync(app, null);
        }

        Assert.Empty(app.WindowsOutput.Changes);
        app.Services.Audio.Trial = null;
        await SettleAsync(app);
        var expected = isStillOn ? Headset.Id : Headphones.Id;
        Assert.Equal((expected, expected, expected), State(app));
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task AProfileThatGoesOffWhileItsSwitchRunsIsTakenBack()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 1);
        app.Services.Profiles.Choose("b");
        app.Services.Profiles.Choose(null);
        app.WindowsOutput.Hold = null;
        hold.SetResult();
        await SettleAsync(app);

        // The profile between never had its turn.
        Assert.Equal([Headset.Id, Headphones.Id], app.WindowsOutput.Changes.Select(change => change.Id));
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task AProfileAndTheUserOneAfterAnotherBothHaveTheirTurn()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        app.Services.Profiles.Choose("a");
        app.WindowsOutput.Hold = null;
        hold.SetResult();
        await SettleAsync(app);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);

        await ChooseAsync(app, null);
        Assert.Equal(Speakers.Id, app.WindowsOutput.Main);
    }

    // A favorite only takes the place of a device that is in the order too.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOrderGoesOnAsAfterAChoiceByHand(bool isInOrder)
    {
        using var app = await StartAsync(isFollowed: true, order: isInOrder ? [Speakers, Headphones, Headset] : [Speakers, Headphones]);
        await ChangeDevicesAsync(app, Headphones, TestApp.Cable, Headset, Monitor, TestApp.Microphone);
        await LookAsync(app);
        await ChooseAsync(app, "a");
        await LookAsync(app);
        Assert.Equal([Headset.Id], app.WindowsOutput.Changes.Select(change => change.Id));

        // The favorite connects.
        await ChangeDevicesAsync(
            app, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset with { IsDefault = true }, Monitor, TestApp.Microphone);
        await LookAsync(app);
        var expected = isInOrder ? Speakers.Id : Headset.Id;
        Assert.Equal((expected, expected, expected), State(app));

        await ChooseAsync(app, null);
        await LookAsync(app);
        expected = isInOrder ? Speakers.Id : Headphones.Id;
        Assert.Equal((expected, expected, expected), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task HearingOneselfEndsWithTheSwitch()
    {
        using var app = await StartAsync();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        await ChooseAsync(app, "a");
        Assert.Equal(0, app.Services.Audio.Microphone.Me);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyForMeHasEndedMutedOnTheDiskBeforeWindowsIsAsked(bool isBack)
    {
        using var app = await StartAsync();
        if (isBack)
        {
            await ChooseAsync(app, "a");
        }

        app.Services.Audio.SetOnlyForMe(true);
        Assert.True(app.Services.Audio.IsOnlyForMe);
        Assert.False(app.Store.Stored.Audio.MicrophoneMix.Muted);
        bool? wasMuted = null;
        app.Catalog.DevicesChanged += (_, _) => wasMuted ??= app.Store.Stored.Audio.MicrophoneMix.Muted;

        await ChooseAsync(app, isBack ? null : "a");

        Assert.True(wasMuted);
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.Equal(isBack ? Headphones.Id : Headset.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task ADeviceThatProfilesHaveLeftIsTheUsersAgain()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await ChooseAsync(app, "b");
        await app.Settings.FlushAsync();
        app.Quit();

        // Chosen in Windows while the app does not run.
        app.WindowsOutput.Change(Headset.Id, main: true, communications: true);
        using var next = await StartAsync(settings: app.Store.Stored, devices: app.Catalog.Devices);
        await ChooseAsync(next, null);
        Assert.Equal((Headset.Id, Headset.Id), (next.WindowsOutput.Main, next.WindowsOutput.Communications));
        Assert.Null(next.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task WhatACrashBetweenTwoProfilesLeftBehindGoesAlongAndComesBack()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Profiles.Choose("b");
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 2);
        var settings = app.Store.Stored;

        // Windows has done only the first of what it was asked.
        var devices = app.Catalog.Devices.Select(device => device with { IsDefault = device.Id == Monitor.Id }).ToList();
        app.WindowsOutput.Hold = null;
        hold.SetResult();
        await SettleAsync(app);

        using var next = await StartAsync(settings: settings, devices: devices);
        await SettleAsync(next);
        Assert.Equal((Monitor.Id, Headset.Id, Headset.Id), State(next));
        next.Services.Profiles.SetPlayOn("b", TestApp.Choose(Speakers));
        await SettleAsync(next);
        Assert.Equal((Speakers.Id, Speakers.Id, Speakers.Id), State(next));
        await ChooseAsync(next, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(next));
        Assert.Null(next.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task AProfileThatIsOnAtTheStartDoesNotSwitchAgain()
    {
        var settings = WithProfiles with { Profiles = WithProfiles.Profiles with { Active = "a", Chosen = "a" } };
        using var app = await StartAsync(settings: settings);
        await SettleAsync(app);
        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task ASwitchThatQuittingInterruptsIsTakenBackAtTheNextStart()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 1);
        app.Quit();
        hold.SetResult();
        await TestApp.WaitUntilAsync(() => app.WindowsOutput is { Main: var main, Communications: var calls } && main == Headset.Id && calls == Headset.Id);
        Assert.NotNull(app.Store.Stored.Profiles.Output);

        // The user had chosen that one by hand, so it is still on.
        using var next = await StartAsync(settings: app.Store.Stored, devices: app.Catalog.Devices);
        await SettleAsync(next);
        Assert.Empty(next.WindowsOutput.Changes);
        await ChooseAsync(next, null);
        Assert.Equal((Headphones.Id, Headphones.Id), (next.WindowsOutput.Main, next.WindowsOutput.Communications));
    }

    // Every state that the disk and Windows are in together while one profile's device follows another and all is taken back.
    [AvaloniaTheory]
    [MemberData(nameof(Together))]
    public async Task AfterACrashAtAnyStepAllIsWhereItWasBefore(bool areCallsTogether, bool isHearingTogether)
    {
        var crashes = new List<Crash>();
        (string?, string?, string?) before;
        using (var app = await StartAsync(areCallsTogether, isHearingTogether))
        {
            before = State(app);
            IReadOnlyList<AudioDeviceInfo> last = app.Catalog.Devices;
            app.Store.AfterSave = () => Add(new(app.Store.Stored, app.Catalog.Devices));
            app.Catalog.DevicesChanged += (_, _) =>
            {
                // Windows changes one after the other.
                var (old, now) = (last, last = app.Catalog.Devices);
                Add(new(app.Store.Stored, [.. now.Select((device, index) => device with { IsDefaultForCalls = old[index].IsDefaultForCalls })]));
                Add(new(app.Store.Stored, now));
            };

            // As a game does it: "Everyday" stays chosen.
            List<ProgramProcess> games = [app.Programs.Run(@"C:\a.exe", 1), app.Programs.Run(@"C:\b.exe", 2)];
            foreach (var game in games)
            {
                app.Programs.Show(game);
                app.Services.Profiles.Settle();
                await SettleAsync(app);
            }

            Assert.Equal("b", app.Services.Profiles.Active?.Id);
            games.ForEach(app.Programs.End);
            app.Services.Profiles.Check();
            await SettleAsync(app);
            await app.Settings.FlushAsync();
            Assert.Equal(before, State(app));

            void Add(Crash crash)
            {
                lock (crashes)
                {
                    crashes.Add(crash);
                }
            }
        }

        Assert.True(crashes.Count > 10, $"{crashes.Count}");
        foreach (var (settings, devices) in crashes)
        {
            // The game has ended too.
            using (var app = await StartAsync(settings: settings, devices: devices))
            {
                await SettleAsync(app);
                AssertIsBack(app);
            }

            // The game still runs, and ends later.
            var programs = new FakePrograms();
            var active = settings.Profiles.Active ?? "a";
            var game = programs.Run($@"C:\{active}.exe", 7);
            using (var app = await StartAsync(settings: settings, devices: devices, programs: programs))
            {
                await SettleAsync(app);
                Assert.Equal(settings.Profiles.Active, app.Services.Profiles.Active?.Id);
                programs.End(game);
                app.Services.Profiles.Check();
                await SettleAsync(app);
                AssertIsBack(app);
            }
        }

        void AssertIsBack(TestApp app)
        {
            Assert.Null(app.Services.Profiles.Active);
            Assert.Null(app.Settings.Current.Profiles.Output);
            Assert.Equal(before, State(app));
        }
    }

    private static AudioDeviceInfo Render(string name) => new($"{{0.0.0.00000000}}.{{{name}}}", name, AudioDeviceDirection.Render, 48000, 2);

    // What Windows plays to, also for calls, and what the user hears SoundNation on.
    private static (string? Main, string? Calls, string? Me) State(TestApp app) =>
        (app.WindowsOutput.Main, app.WindowsOutput.Communications, app.Settings.Current.Audio.Me?.DeviceId);

    private static async Task<TestApp> StartAsync(
        bool areCallsTogether = true,
        bool isHearingTogether = true,
        AppSettings? settings = null,
        IReadOnlyList<AudioDeviceInfo>? devices = null,
        FakePrograms? programs = null,
        bool isFollowed = false,
        ImmutableArray<AudioDeviceInfo> order = default)
    {
        settings ??= WithProfiles with
        {
            Audio = WithProfiles.Audio with { Me = TestApp.Choose(isHearingTogether ? Headphones : Speakers) },
            Outputs = new() { Order = order.IsDefault ? [] : [.. order.Select(TestApp.Choose)], Followed = isFollowed },
        };
        var app = new TestApp(settings, programs: programs);
        app.Catalog.Devices = devices ?? WithCalls(Headphones, Speakers, TestApp.Cable, Headset, Monitor, TestApp.Microphone);
        if (!areCallsTogether)
        {
            app.WindowsOutput.Communications = Speakers.Id;
        }

        // The tests say when the devices are quiet, and when a game has been in front for long enough.
        app.Services.Outputs.QuietTime = TimeSpan.FromHours(1);
        app.Services.Profiles.SettleTime = app.Services.Profiles.CheckTime = TimeSpan.FromHours(1);
        await app.StartAsync();
        await app.Services.Devices.Load();
        return app;
    }

    private static AudioDeviceInfo[] WithCalls(params AudioDeviceInfo[] devices) => [.. devices.Select(device => device with { IsDefaultForCalls = device.IsDefault })];

    private static async Task ChangeDevicesAsync(TestApp app, params AudioDeviceInfo[] devices)
    {
        devices = WithCalls(devices);
        app.Catalog.Devices = devices;
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => app.Services.Devices.Playback.SequenceEqual(devices.Where(device => device.Direction == AudioDeviceDirection.Render)));
    }

    private static async Task ChooseAsync(TestApp app, string? id)
    {
        app.Services.Profiles.Choose(id);
        await SettleAsync(app);
    }

    private static async Task SwitchByHandAsync(TestApp app, AudioDeviceInfo device, bool isInWindows)
    {
        if (isInWindows)
        {
            app.WindowsOutput.Change(device.Id, main: true, communications: true);
            await TestApp.WaitUntilAsync(() => app.Services.Outputs.CurrentId == device.Id);
        }
        else
        {
            app.Services.Outputs.SwitchTo(device.Id, OutputReason.Page);
        }

        await SettleAsync(app);
    }

    private static async Task LookAsync(TestApp app)
    {
        app.Services.Outputs.Look();
        await SettleAsync(app);
    }

    private static void Release(TestApp app, TaskCompletionSource hold)
    {
        app.Store.HoldSaves = null;
        hold.SetResult();
    }

    // Until the switch is done and the app has seen what Windows says about it.
    private static async Task SettleAsync(TestApp app)
    {
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        await app.Services.Devices.Load();
        Dispatcher.UIThread.RunJobs();
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
    }

    private sealed record Crash(AppSettings Settings, IReadOnlyList<AudioDeviceInfo> Devices);
}
