using System.Collections.Immutable;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;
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
        Assert.Equal(Noted(areCallsTogether, isHearingTogether), app.Settings.Current.Profiles.Output);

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
        Assert.Equal(Noted(areCallsMoved: true, isHearingMoved: false) with { Main = [] }, app.Settings.Current.Profiles.Output);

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
    public async Task WhatWasLeftDoesNotTakeThePlaceOfALaterChoice()
    {
        using var app = await StartAsync();
        app.WindowsOutput.IsSilent = true;
        await ChooseAsync(app, "a");
        Assert.Empty(app.WindowsOutput.Changes);

        app.WindowsOutput.IsSilent = false;
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 1);
        await app.Services.Devices.Load();
        app.WindowsOutput.Hold = null;
        hold.SetResult();
        await SettleAsync(app);
        Assert.Equal((Speakers.Id, Speakers.Id, Speakers.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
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
        Assert.Equal(Noted(areCallsMoved: false, isHearingMoved: true), app.Settings.Current.Profiles.Output);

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

    // Also if it is another microphone that ended it, in the switch of the profile itself.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnTheWayBackAMuteThatIsNotSavedYetIsWaitedFor(bool hasOtherMicrophone)
    {
        using var app = await StartAsync();
        app.Services.Profiles.SetOwn("a", ProfilePart.Microphone, hasOtherMicrophone);
        await ChooseAsync(app, "a");
        if (hasOtherMicrophone)
        {
            app.Services.Audio.SelectDevice(EndpointRole.Microphone, new("{other}", "Other", AudioDeviceDirection.Capture, 48000, 1));
        }

        await app.Settings.FlushAsync();
        app.Services.Audio.SetOnlyForMe(true);
        Assert.True(app.Services.Audio.IsOnlyForMe);
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose(null);
        await TestApp.WaitUntilAsync(() => !app.Services.Audio.IsOnlyForMe);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(app.WindowsOutput.Changes);

        bool? wasMuted = null;
        app.Catalog.DevicesChanged += (_, _) => wasMuted ??= app.Store.Stored.Audio.MicrophoneMix.Muted;
        Release(app, hold);
        await SettleAsync(app);
        Assert.True(wasMuted);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    // The microphone is turned off, or an unmute from before is still on its way to the disk: that would come after the mute that is there.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnTheWayBackAllThatIsStillToBeSavedIsWaitedFor(bool isTurnedOff)
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        var audio = app.Services.Audio;
        audio.SetMuted(EngineChannel.Microphone, !isTurnedOff);
        await app.Settings.FlushAsync();
        var hold = app.Store.HoldSaves = new();
        if (isTurnedOff)
        {
            audio.SetMicrophoneOn(false);
        }
        else
        {
            audio.SetMuted(EngineChannel.Microphone, false);
            audio.SetOnlyForMe(true);
            Assert.True(audio.IsOnlyForMe);
        }

        app.Services.Profiles.Choose(null);
        await TestApp.WaitUntilAsync(() => !audio.IsOnlyForMe);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);

        var crashes = new List<AppSettings>();
        app.Catalog.DevicesChanged += (_, _) => crashes.Add(app.Store.Stored);
        app.Store.AfterSave = () =>
        {
            if (app.WindowsOutput.Main == Headphones.Id)
            {
                crashes.Add(app.Store.Stored);
            }
        };
        Release(app, hold);
        await SettleAsync(app);
        await app.Settings.FlushAsync();
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.NotEmpty(crashes);
        Assert.All(crashes, settings => Assert.True(settings.Audio.MicrophoneMix.Muted || settings.Audio.EffectiveVoiceSource == VoiceSourceChoice.None));
    }

    // The way back is no longer noted once it was begun, and the same profile goes on again.
    [AvaloniaFact]
    public async Task AProfileThatGoesOffAndOnWhileTheDiskIsSlowKeepsItsWayBack()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await app.Settings.FlushAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose(null);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        app.Services.Profiles.Choose("a");
        var hasLostTheWay = false;
        app.Store.AfterSave = () => hasLostTheWay |= app.WindowsOutput.Main == Headset.Id && app.Store.Stored.Profiles.Output is null;
        Release(app, hold);
        await SettleAsync(app);
        await app.Settings.FlushAsync();
        Assert.False(hasLostTheWay);
        Assert.Equal((Headset.Id, Headset.Id, Headset.Id), State(app));
        Assert.Equal(Noted(areCallsMoved: true, isHearingMoved: true), app.Store.Stored.Profiles.Output);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheUserPutsOnTheProfilesDeviceWhileTheNoteIsSavedStaysThere(bool areCalls)
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        await MoveAsync(app, Headset, areCalls);
        Release(app, hold);
        await SettleAsync(app);
        Assert.Equal((Headset.Id, Headset.Id, Headset.Id), State(app));
        Assert.Equal(Noted(areCallsMoved: !areCalls, isHearingMoved: areCalls), app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, areCalls ? Headset.Id : Headphones.Id, areCalls ? Headphones.Id : Headset.Id), State(app));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheUserTakesAwayFromTheProfilesDeviceIsTheirsAlsoIfTheyPutItBack(bool areCalls)
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await MoveAsync(app, Speakers, areCalls);
        await MoveAsync(app, Headset, areCalls);
        Assert.Equal(Noted(areCallsMoved: !areCalls, isHearingMoved: areCalls), app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, "b");
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, areCalls ? Headset.Id : Headphones.Id, areCalls ? Headphones.Id : Headset.Id), State(app));
    }

    // Windows did not switch, and did not say so at first.
    [AvaloniaFact]
    public async Task ADeviceThatTheUserChoosesAfterARefusalIsTheirs()
    {
        using var app = await StartAsync();
        app.WindowsOutput.Refuses = true;
        await ChooseWithoutAnswerAsync(app, () => { });
        await SettleAsync(app);
        Assert.Equal(Headphones.Id, app.Services.Outputs.CurrentId);
        Assert.Null(app.Settings.Current.Profiles.Output);

        app.WindowsOutput.Refuses = false;
        await SwitchByHandAsync(app, Headset, isInWindows: true);
        await ChooseAsync(app, null);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
    }

    // Windows switches, does not say so, and tells of the change much later.
    [AvaloniaFact]
    public async Task TheLateNewsOfItsOwnSwitchIsNoChoiceOfTheUser()
    {
        using var app = await StartAsync();
        app.WindowsOutput.IsNewsLate = true;
        await ChooseWithoutAnswerAsync(app, () => { });
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);

        app.WindowsOutput.IsNewsLate = false;
        app.Catalog.RaiseDevicesChanged();
        await SettleAsync(app);
        Assert.NotNull(app.Settings.Current.Profiles.Output);
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    // The list has the devices then, but not yet which one is in use for everything or for calls.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfWindowsIsSilentAfterASwitchAListWithoutTheDeviceInUseLosesNothing(bool isForCalls)
    {
        using var app = await StartAsync();
        app.WindowsOutput.IsNewsLate = true;
        await ChooseWithoutAnswerAsync(app, () =>
            app.Catalog.Distort = device => isForCalls ? device with { IsDefaultForCalls = false } : device with { IsDefault = false });
        app.Catalog.Distort = null;
        app.WindowsOutput.IsNewsLate = false;
        await SettleAsync(app);
        Assert.Equal((Headset.Id, Headset.Id, Headset.Id), State(app));

        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
    }

    // Windows did only the first of its steps. The list does not have that one.
    [AvaloniaFact]
    public async Task IfWindowsIsSilentAfterItSwitchedOnlyTheConsoleThatGoesBackToo()
    {
        using var app = await StartAsync();
        app.WindowsOutput.Refuses = true;
        await ChooseWithoutAnswerAsync(app, () => app.WindowsOutput.AfterChange = now => now with { Console = Headset.Id });
        Assert.Equal(Headphones.Id, app.WindowsOutput.Main);

        app.WindowsOutput.Refuses = false;
        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, true, false), app.WindowsOutput.Changes[^1]);
    }

    [AvaloniaFact]
    public async Task IfWindowsIsSilentAfterASwitchAndTheUserGoesBackAtOnceTheRestIsTheirs()
    {
        using var app = await StartAsync();
        app.WindowsOutput.IsNewsLate = true;
        await ChooseWithoutAnswerAsync(app, () => app.Services.Devices.Changed += GoBack);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, Headset.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);

        await ChooseAsync(app, null);
        Assert.Equal((Headphones.Id, Headset.Id, Headphones.Id), State(app));

        // As soon as the list has the switch, and before the app goes on.
        void GoBack(object? sender, EventArgs e)
        {
            if (app.Services.Outputs.CurrentId == Headset.Id)
            {
                app.Services.Devices.Changed -= GoBack;
                app.WindowsOutput.Change(Headphones.Id, main: true, communications: false);
                _ = app.Services.Devices.Load();
            }
        }
    }

    // Such as from a backup. The next save, which is that of the profile, puts only its own change into it.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASilentMicrophoneIsSavedAgainIfSomebodyPutAFileThereThatDoesNotHaveIt(bool isTurnedOff)
    {
        using var app = await StartAsync();
        if (isTurnedOff)
        {
            app.Services.Audio.SetMicrophoneOn(false);
        }
        else
        {
            app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
        }

        await app.Settings.FlushAsync();
        await app.Store.SaveAsync(WithProfiles with { LowImpactMode = true }, TestContext.Current.CancellationToken);
        var crashes = new List<AppSettings>();
        app.Catalog.DevicesChanged += (_, _) => crashes.Add(app.Store.Stored);
        await ChooseAsync(app, "a");
        await ChooseAsync(app, null);
        Assert.Equal([Headset.Id, Headphones.Id], app.WindowsOutput.Changes.Select(change => change.Id));
        Assert.Equal(2, crashes.Count);
        Assert.NotNull(crashes[0].Profiles.Output);
        foreach (var saved in crashes)
        {
            using var next = await StartAsync(settings: saved, devices: app.Catalog.Devices);
            Assert.False(next.Engine.WasMicrophoneHeard);
        }

        await app.Settings.FlushAsync();
        Assert.True(app.Store.Stored.LowImpactMode);
    }

    // Each look at Windows ends while something else is being saved, and that is saved right after it.
    [AvaloniaFact]
    public async Task TheOutputGoesBackHoweverOftenSomethingElseIsSavedMeanwhile()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await app.Settings.FlushAsync();
        var saves = 0;
        app.WindowsOutput.AfterChange = now =>
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                if (saves < 20)
                {
                    saves++;
                    app.Store.HoldSaves = new();
                    app.Settings.Save(settings => settings with { CloseToTray = !settings.CloseToTray });
                }
            });
            return now;
        };
        new SavingAfterEachStep(app).Run(() => app.Services.Profiles.Choose(null));
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        Assert.Equal((20, Headphones.Id), (saves, app.WindowsOutput.Main));
    }

    // The user mutes themselves while Windows is looked at. That cannot be saved, and is tried again at once.
    [AvaloniaFact]
    public async Task TheWayBackWaitsForASaveThatIsTriedAgain()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await app.Settings.FlushAsync();
        var (hold, again) = (new TaskCompletionSource(), new TaskCompletionSource());
        app.WindowsOutput.AfterChange = now =>
        {
            app.WindowsOutput.AfterChange = null;
            app.Settings.FlushAsync().Wait(TimeSpan.FromSeconds(20));
            Dispatcher.UIThread.Invoke(() =>
            {
                app.Store.HoldSaves = hold;
                app.Store.FailWith = new IOException("locked");
                app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
            });
            return now;
        };
        app.Settings.SaveEnded += (_, error) =>
        {
            if (error is not null && app.Store.FailWith is not null)
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    app.Store.FailWith = null;
                    app.Store.HoldSaves = again;
                    app.Settings.RetrySave();
                });
            }
        };
        var told = new List<string?>();
        app.Services.Notices.PropertyChanged += (_, _) => told.Add(app.Services.Notices.Text);
        app.Services.Profiles.Choose(null);
        await TestApp.WaitUntilAsync(() => app.Store.HoldSaves == hold);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        hold.SetResult();
        await TestApp.WaitUntilAsync(() => app.Store.HoldSaves == again);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Release(app, again);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.True(app.Store.Stored.Audio.MicrophoneMix.Muted);
        Assert.DoesNotContain(told, text => text?.Contains("could not save", StringComparison.Ordinal) == true);
    }

    // Nobody is muted, or the disk has it already.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOutputGoesBackAlsoIfNothingCanBeSavedAnyMore(bool isMuted)
    {
        using var app = await StartAsync();
        app.Services.Audio.SetMuted(EngineChannel.Microphone, isMuted);
        await ChooseAsync(app, "a");
        await app.Settings.FlushAsync();

        // It takes a while until that is known.
        var told = new List<string?>();
        app.Services.Notices.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Notices.Text))
            {
                told.Add(app.Services.Notices.Text);
            }
        };
        var hold = app.Store.HoldSaves = new();
        app.Store.FailWith = new IOException("full");
        app.Services.Profiles.Choose(null);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Release(app, hold);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
        Assert.Equal(["Your output is Headphones again."], told);
    }

    [AvaloniaFact]
    public async Task WhileAMuteCannotBeSavedTheOutputDoesNotGoBack()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        app.Services.Audio.SetOnlyForMe(true);
        app.Store.FailWith = new IOException("full");
        await ChooseAsync(app, null);
        Assert.Equal((Headset.Id, Headset.Id, Headset.Id), State(app));
        Assert.True(app.Services.Audio.Microphone.Muted);
        Assert.Equal(
            Texts.OnlyForMe_Ended + " Your output did not go back to Headphones after the profile, because SoundNation could not save that you are muted. You can switch it yourself.",
            app.Services.Notices.Text);

        // The next change of the devices is the next chance. It is not told again if that is none.
        app.Services.Notices.Dismiss();
        app.Catalog.RaiseDevicesChanged();
        await SettleAsync(app);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.Null(app.Services.Notices.Text);
        app.Store.FailWith = null;
        app.Settings.RetrySave();
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Main == Headphones.Id);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(app));
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task OnlyForMeThatBeginsWhileTheNoteIsSavedEndsMutedOnTheDiskToo()
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        app.Services.Audio.SetOnlyForMe(true);
        Assert.True(app.Services.Audio.IsOnlyForMe);

        bool? wasMuted = null;
        app.Catalog.DevicesChanged += (_, _) => wasMuted ??= app.Store.Stored.Audio.MicrophoneMix.Muted;
        Release(app, hold);
        await SettleAsync(app);
        Assert.True(wasMuted);
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
    }

    [AvaloniaFact]
    public async Task AProfileThatGoesOffWhileTheMuteIsSavedSwitchesNothing()
    {
        using var app = await StartAsync();
        app.Services.Audio.SetOnlyForMe(true);
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => !app.Services.Audio.IsOnlyForMe);
        app.Services.Profiles.Choose(null);
        Release(app, hold);
        await SettleAsync(app);
        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    // The last look is on its way, and nothing is saved any more.
    [AvaloniaTheory]
    [InlineData("setup")]
    [InlineData("others")]
    [InlineData("silence")]
    [InlineData("mute")]
    public async Task WhatChangesDuringTheLastLookStillCounts(string what)
    {
        using var app = await StartAsync();
        var hold = app.Store.HoldSaves = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.Settings.Current.Profiles.Output is not null);
        var reading = app.WindowsOutput.Reading = new();
        var resume = app.WindowsOutput.HoldRead = new();
        Release(app, hold);
        await TestApp.WaitUntilAsync(() => reading.Task.IsCompleted);
        bool? wasMuted = null;
        switch (what)
        {
            case "setup":
                app.Services.Audio.Trial = app.Settings.Current.Audio;
                break;
            case "others":
                app.Services.Audio.SelectDevice(EndpointRole.Others, Headset);
                break;
            case "silence":
                app.WindowsOutput.FailingReads = 1;
                break;
            default:
                app.Services.Audio.SetMuted(EngineChannel.Microphone, true);
                app.Catalog.DevicesChanged += (_, _) => wasMuted ??= app.Store.Stored.Audio.MicrophoneMix.Muted;
                break;
        }

        app.WindowsOutput.HoldRead = null;
        resume.SetResult();
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        Assert.Equal(what == "mute" ? Headset.Id : Headphones.Id, app.WindowsOutput.Main);
        Assert.Equal(what == "mute" ? true : null, wasMuted);

        // Each has another end.
        app.Services.Audio.Trial = null;
        await SettleAsync(app);
        Assert.Equal(what == "others" ? Headphones.Id : Headset.Id, app.WindowsOutput.Main);
        Assert.Equal(what == "others", app.Settings.Current.Profiles.Output is null);
    }

    [AvaloniaFact]
    public async Task AChoiceInWindowsCountsAlsoBeforeTheNewsOfItComes()
    {
        using var app = await StartAsync();
        var reading = app.WindowsOutput.Reading = new();
        var resume = app.WindowsOutput.HoldRead = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => reading.Task.IsCompleted);
        app.Catalog.Devices = [.. app.Catalog.Devices.Select(device => device with { IsDefault = device.Id == Speakers.Id })];
        app.WindowsOutput.HoldRead = null;
        resume.SetResult();
        await SettleAsync(app);
        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Null(app.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task ADeviceThatGoesBeforeTheNewsOfItComesDoesNotStopTheProfile()
    {
        using var app = await StartAsync();
        var reading = app.WindowsOutput.Reading = new();
        var resume = app.WindowsOutput.HoldRead = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => reading.Task.IsCompleted);
        app.Catalog.Devices = WithCalls(Speakers with { IsDefault = true }, TestApp.Cable, Headset, Monitor, TestApp.Microphone);
        app.WindowsOutput.HoldRead = null;
        resume.SetResult();
        await SettleAsync(app);
        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.Equal(Speakers.Id, app.Settings.Current.Profiles.Output?.Before);
    }

    // The app ends after the switch, before it has noted that all of it is done.
    [AvaloniaFact]
    public async Task ADeviceThatProfilesHaveLeftIsTheUsersAgainAlsoAfterACrash()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await ChooseAsync(app, "b");
        await app.Settings.FlushAsync();
        var crashed = app.Store.Saved.Last(saved => saved.Audio.Me?.DeviceId == Monitor.Id && saved.Profiles.Output?.Calls.Contains(Headset.Id) == true);

        using var next = await StartAsync(settings: crashed, devices: app.Catalog.Devices);
        await SettleAsync(next);
        Assert.Equal([Monitor.Id], next.Settings.Current.Profiles.Output?.Calls);
        next.WindowsOutput.Change(Headset.Id, main: false, communications: true);
        await SettleAsync(next);
        await ChooseAsync(next, null);
        Assert.Equal((Headphones.Id, Headset.Id, Headphones.Id), State(next));
    }

    // The app ends after Windows has switched, and what the user hears of SoundNation is on the device before.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatACrashLeftBehindIsTheProfilesAndWhatTheUserPutsBesideItIsTheirs(bool isBroughtTogether)
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await ChooseAsync(app, "b");
        await app.Settings.FlushAsync();
        var crashed = app.Store.Saved.Last(saved => saved.Profiles.Output?.To == Monitor.Id && saved.Audio.Me?.DeviceId == Headset.Id);

        using var next = await StartAsync(settings: crashed, devices: app.Catalog.Devices);
        await SettleAsync(next);
        Assert.Equal((Monitor.Id, Monitor.Id, Headset.Id), State(next));
        if (isBroughtTogether)
        {
            // By another profile with the same device.
            next.Services.Profiles.SetPlayOn("none", TestApp.Choose(Monitor));
            await ChooseAsync(next, "none");
            Assert.Equal((Monitor.Id, Monitor.Id, Monitor.Id), State(next));
        }
        else
        {
            next.WindowsOutput.Change(Headset.Id, main: false, communications: true);
            await SettleAsync(next);
        }

        await ChooseAsync(next, null);
        Assert.Equal((Headphones.Id, isBroughtTogether ? Headphones.Id : Headset.Id, Headphones.Id), State(next));
        Assert.Null(next.Settings.Current.Profiles.Output);
    }

    [AvaloniaFact]
    public async Task AStartWithoutTheDeviceOfTheProfileForgetsNothing()
    {
        using var app = await StartAsync();
        await ChooseAsync(app, "a");
        await app.Settings.FlushAsync();
        app.Quit();

        using var next = await StartAsync(settings: app.Store.Stored, devices: WithCalls(Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, TestApp.Cable, TestApp.Microphone));
        await SettleAsync(next);
        await ChangeDevicesAsync(next, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset with { IsDefault = true }, TestApp.Microphone);
        await ChooseAsync(next, null);
        Assert.Equal((Headphones.Id, Headphones.Id, Headphones.Id), State(next));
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

    // Lets a save that is held go on after each step of what runs on the UI thread, so that the step has seen it under way.
    private sealed class SavingAfterEachStep(TestApp app) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => Dispatcher.UIThread.Post(() => Run(() => d(state)));

        public void Run(Action step)
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                step();
            }
            finally
            {
                SetSynchronizationContext(before);
                if (app.Store.HoldSaves is { } hold)
                {
                    Release(app, hold);
                }
            }
        }
    }

    // Profile "a", for whose switch Windows does not say what came of it at first.
    private static async Task ChooseWithoutAnswerAsync(TestApp app, Action prepare)
    {
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Profiles.Choose("a");
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 1);
        app.WindowsOutput.FailingReads = 1;
        prepare();
        app.WindowsOutput.Hold = null;
        hold.SetResult();
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
    }

    // As the user does it: calls in Windows, and what they hear of SoundNation on the page Devices.
    private static async Task MoveAsync(TestApp app, AudioDeviceInfo device, bool areCalls)
    {
        if (areCalls)
        {
            app.WindowsOutput.Change(device.Id, main: false, communications: true);
        }
        else
        {
            app.Services.Audio.SelectDevice(EndpointRole.Me, device);
        }

        await app.Services.Devices.Load();
        Dispatcher.UIThread.RunJobs();
    }

    // From the headphones to the headset.
    private static ProfileOutput Noted(bool areCallsMoved, bool isHearingMoved) => new()
    {
        Before = Headphones.Id,
        To = Headset.Id,
        Main = [Headset.Id],
        Calls = areCallsMoved ? [Headset.Id] : [],
        Hearing = isHearingMoved ? [Headset.Id] : [],
    };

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
