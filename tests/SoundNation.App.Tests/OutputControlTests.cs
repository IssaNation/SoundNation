using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The rules themselves are tested without the app, in <c>OutputSwitchTests</c> and <c>OutputFollowerTests</c>.
/// </summary>
public sealed class OutputControlTests
{
    private static readonly AudioDeviceInfo Headphones = TestApp.Headphones;
    private static readonly AudioDeviceInfo Speakers = Render("Speakers");
    private static readonly AudioDeviceInfo Headset = Render("Headset");
    private static readonly AudioDeviceInfo Monitor = Render("Monitor");

    private const string NotAll = "Windows did not move all sound to Speakers. You can choose the output in the sound settings of Windows.";

    [AvaloniaFact]
    public async Task ASwitchTakesCallsAndHearingAlong()
    {
        using var app = await StartAsync();

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal([(Speakers.Id, true, true)], app.WindowsOutput.Changes);
        Assert.Equal(TestApp.Choose(Speakers), app.Settings.Current.Audio.Me);
        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task WhatTheUserChoseOnItsOwnStays()
    {
        using var app = await StartAsync();
        app.WindowsOutput.Communications = Headset.Id;
        app.Services.Audio.SelectDevice(EndpointRole.Me, Headset);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal([(Speakers.Id, true, false)], app.WindowsOutput.Changes);
        Assert.Equal(Headset.Id, app.Settings.Current.Audio.Me!.DeviceId);
    }

    [AvaloniaFact]
    public async Task ADeviceIsNotUsedAnyMoreAndStaysInTheList()
    {
        using var app = await StartAsync();
        var outputs = app.Services.Outputs;
        Assert.Null(outputs.Before);
        outputs.GoBack(OutputReason.Page);
        Assert.False(outputs.IsSwitching);

        outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);
        outputs.SwitchTo(Headset.Id, OutputReason.Elsewhere);
        await SettleAsync(app);
        Assert.Equal([null, null, "Headphones"], outputs.GetOrder().Select(entry => entry.Before));

        outputs.GoBack(OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal(Headphones.Id, outputs.CurrentId);
        Assert.Equal(TestApp.Choose(Headphones), app.Settings.Current.Audio.Me);
        Assert.Null(app.Settings.Current.Outputs.Taken);
        Assert.Equal(["Headphones", "Speakers", "Headset"], outputs.GetOrder().Select(entry => entry.Name));
        Assert.All(outputs.GetOrder(), entry => Assert.Null(entry.Before));
    }

    [AvaloniaFact]
    public async Task WhereWindowsWentByItselfOrWhatIsGoneIsNoWayBack()
    {
        using var app = await StartAsync();
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);
        Assert.Equal(Headphones.Id, app.Services.Outputs.Before!.Id);

        // Unplugged, and back.
        await ChangeDevicesAsync(app, Speakers with { IsDefault = true }, Headset);
        Assert.Null(app.Services.Outputs.Before);
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, Headset);
        Assert.Equal(Headphones.Id, app.Services.Outputs.Before!.Id);

        // Somebody chooses another one in Windows, and the first one there again: that is their own choice now.
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers, Headset with { IsDefault = true });
        Assert.Null(app.Services.Outputs.Before);
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, Headset);
        Assert.Null(app.Services.Outputs.Before);
    }

    [AvaloniaFact]
    public async Task AMicrophoneThatIsOffIsNotHeardOnTheSpeakersOnceItIsOnAgain()
    {
        using var app = await StartAsync();
        app.Services.Outputs.LetSoundsFollow();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        app.Services.Audio.SetMicrophoneOn(false);

        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true });
        app.Services.Audio.SetMicrophoneOn(true);

        Assert.Equal(Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal(0, app.Services.Audio.Microphone.Me);

        // Nobody heard themselves, so there is nothing to say.
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task ADeviceChosenForSoundNationWhileWindowsSwitchesStays()
    {
        using var app = await StartAsync();
        app.Services.Outputs.LetSoundsFollow();
        var hold = app.WindowsOutput.Hold = new();

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count > 0);
        app.Services.Audio.SelectOwnHearing(Headphones);
        hold.SetResult();
        await SettleAsync(app);

        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
        Assert.Equal(TestApp.Choose(Headphones), app.Settings.Current.Audio.Me);
    }

    [AvaloniaFact]
    public async Task ASwitchThatWindowsRefusedLeavesNoWayBack()
    {
        using var app = await StartAsync();
        app.WindowsOutput.Refuses = true;

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Null(app.Settings.Current.Outputs.Taken);
    }

    [AvaloniaFact]
    public async Task SoundsThatFollowTheOutputGoWhereverItGoes()
    {
        using var app = await StartAsync();
        app.Services.Audio.SelectDevice(EndpointRole.Me, Headset);

        app.Services.Outputs.LetSoundsFollow();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(TestApp.Choose(Headphones), app.Settings.Current.Audio.Me);

        // Somebody chooses another one in Windows, while the user hears themselves.
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, Headset);
        Assert.Equal(Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal(0, app.Services.Audio.Microphone.Me);
        Assert.StartsWith("Your output is Speakers now. \"Hear yourself\" is off", app.Services.Notices.Text, StringComparison.Ordinal);

        // Unplugged: Windows goes to the next one by itself.
        await ChangeDevicesAsync(app, Headset with { IsDefault = true });
        Assert.Equal(Headset.Id, app.Settings.Current.Audio.Me!.DeviceId);

        // What others hear is never for the user, whatever Windows plays to.
        await ChangeDevicesAsync(app, Headset, TestApp.Cable with { IsDefault = true });
        Assert.Equal(Headset.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task ADeviceOnlyForSoundNationStaysAlsoIfItIsTheOutput()
    {
        using var app = await StartAsync();
        app.Services.Audio.SelectOwnHearing(Headphones);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
        Assert.Equal(TestApp.Choose(Headphones), app.Settings.Current.Audio.Me);
    }

    [AvaloniaFact]
    public async Task AtTheStartSoundsGoToTheOutputThatWasChosenMeanwhile()
    {
        using var app = new TestApp(TestApp.SetUp with { Audio = TestApp.SetUp.Audio with { Me = TestApp.Choose(Headphones), MeFollowsOutput = true } });
        app.Catalog.Devices = WithCalls(Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, TestApp.Cable, TestApp.Microphone);

        await app.StartAsync();

        await TestApp.WaitUntilAsync(() => app.Settings.Current.Audio.Me?.DeviceId == Speakers.Id);
    }

    [AvaloniaFact]
    public async Task HearingOneselfEndsWithTheMoveToAnotherDevice()
    {
        using var app = await StartAsync();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal(0, app.Services.Audio.Microphone.Me);
        Assert.Equal("Your output is Speakers now. \"Hear yourself\" is off, because on speakers your microphone would howl.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task HearingOneselfGoesOnWhereItStays()
    {
        using var app = await StartAsync();
        app.Services.Audio.SelectDevice(EndpointRole.Me, Headset);
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal(1, app.Services.Audio.Microphone.Me);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfWindowsDoesNotTakeItNothingElseChangesAndTheUserIsTold(bool isSilent)
    {
        using var app = await StartAsync();
        (app.WindowsOutput.Refuses, app.WindowsOutput.IsSilent) = (!isSilent, isSilent);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.Equal(isSilent ? 0 : 1, app.WindowsOutput.Changes.Count);
        Assert.Equal(Headphones.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal(Headphones.Id, app.Services.Outputs.CurrentId);
        Assert.Equal("Windows did not switch to Speakers. You can choose the output in the sound settings of Windows.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task WhatOthersHearAndWhatIsGoneIsNeverSwitchedTo()
    {
        using var app = await StartAsync();

        app.Services.Outputs.SwitchTo(TestApp.Cable.Id, OutputReason.Page);
        await SettleAsync(app);
        app.Services.Outputs.SwitchTo("{gone}", OutputReason.Page);
        await SettleAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task ANewerWishReplacesOneThatWaits()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.Hold = new();

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        app.Services.Outputs.SwitchTo(Headphones.Id, OutputReason.Page);
        app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);
        hold.SetResult();
        await SettleAsync(app);

        Assert.Equal([Speakers.Id, Headset.Id], app.WindowsOutput.Changes.Select(change => change.Id));
        Assert.Equal(Headset.Id, app.Settings.Current.Audio.Me!.DeviceId);
    }

    [AvaloniaFact]
    public async Task TheHotkeyGoesThroughTheOrderAndSaysWhere()
    {
        using var app = await StartAsync();
        var answers = new List<string>();
        app.Services.Outputs.Answered += (_, text) => answers.Add(text);
        app.Services.DeviceNames.Set(Speakers.Id, "Desk");
        app.Services.Hotkeys.Set(HotkeyAction.SwitchOutput, HotkeySetting.For(Chord.Parse("F8")));

        for (var i = 0; i < 3; i++)
        {
            Press(app, "F8");
            await SettleAsync(app);
        }

        Assert.Equal(["Desk", "Headset", "Headphones"], answers);
    }

    [AvaloniaFact]
    public async Task EachPressCountsAlsoWhileASwitchRuns()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Hotkeys.Set(HotkeyAction.SwitchOutput, HotkeySetting.For(Chord.Parse("F8")));

        Press(app, "F8");
        Press(app, "F8");
        hold.SetResult();
        await SettleAsync(app);

        Assert.Equal(Headset.Id, app.Services.Outputs.CurrentId);
    }

    [AvaloniaFact]
    public async Task TheFirstPressReadsTheDevices()
    {
        using var app = Create();
        await app.StartAsync();
        Assert.False(app.Services.Devices.IsLoaded);

        await app.Services.Outputs.SwitchToNextAsync();
        await SettleAsync(app);

        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
    }

    [AvaloniaTheory]
    [InlineData(true, "No other device connected")]
    [InlineData(false, "No devices to switch between yet")]
    public async Task WithNothingToSwitchToTheHotkeySaysSo(bool hasOrder, string expected)
    {
        using var app = await StartAsync();
        string? answer = null;
        app.Services.Outputs.Answered += (_, text) => answer = text;
        app.Settings.Save(settings => settings with { Outputs = new() { Order = hasOrder ? [TestApp.Choose(Headphones)] : [] } });

        await app.Services.Outputs.SwitchToNextAsync();

        Assert.Equal(expected, answer);
        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task TheDevicesAreReadAtTheStartOnlyIfTheOrderIsFollowed()
    {
        using (var app = Create())
        {
            await app.StartAsync();
            Assert.Equal(0, app.Catalog.EnumerateCalls);
        }

        using (var app = Create(isFollowed: true))
        {
            await app.StartAsync();
            await TestApp.WaitUntilAsync(() => app.Services.Devices.IsLoaded);
            await SettleAsync(app);
            Assert.Empty(app.WindowsOutput.Changes);
        }
    }

    [AvaloniaFact]
    public async Task ALossAndAReturnAreFollowedOnceTheDevicesAreQuiet()
    {
        using var app = await StartAsync(isFollowed: true);

        // Windows moves on by itself, and not to the next one of the order.
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        Assert.Empty(app.WindowsOutput.Changes);
        await LookAsync(app);
        Assert.Equal((Speakers.Id, true, true), Assert.Single(app.WindowsOutput.Changes));
        Assert.Equal(Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal("Your output is Speakers now, as in your order.", app.Services.Notices.Text);

        // The switch itself is no event.
        await LookAsync(app);
        Assert.Single(app.WindowsOutput.Changes);

        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, TestApp.Cable, Headset);
        await LookAsync(app);
        Assert.Equal(Headphones.Id, app.WindowsOutput.Changes[^1].Id);
        Assert.Equal(Headphones.Id, app.Settings.Current.Audio.Me!.DeviceId);
    }

    [AvaloniaFact]
    public async Task ADeviceOfTheirOwnForCallsStaysWithWindowsWhenAnotherOneGoes()
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, Headset with { IsDefaultForCalls = true });
        await LookAsync(app);

        // Windows moves everything to the device for calls, because that is the only one it knows.
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true, IsDefaultForCalls = true });
        await LookAsync(app);

        Assert.Equal([(Speakers.Id, true, false)], app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task HearingFollowsAlsoWhenWindowsHasAlreadySwitched()
    {
        using var app = await StartAsync(isFollowed: true);

        await ChangeDevicesAsync(app, Speakers with { IsDefault = true }, TestApp.Cable, Headset);
        await LookAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Equal(Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal("Your output is Speakers now, as in your order.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task AListThatCannotBeReadIsNoList()
    {
        using var app = await StartAsync(isFollowed: true);
        var devices = app.Catalog.Devices;

        app.Catalog.IsUnavailable = true;
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => !app.Services.Devices.IsRead);
        await LookAsync(app);
        app.Catalog.IsUnavailable = false;
        await ChangeDevicesAsync(app, [.. devices]);
        await LookAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task ASwitchByHandCountsMoreThanAChangeBeforeIt()
    {
        using var app = await StartAsync(isFollowed: true);
        app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);
        await SettleAsync(app);
        await LookAsync(app);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        await LookAsync(app);

        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Elsewhere);
        await SettleAsync(app);
        await LookAsync(app);

        Assert.Equal([Headset.Id, Speakers.Id], app.WindowsOutput.Changes.Select(change => change.Id));
    }

    [AvaloniaFact]
    public async Task WhatOthersHearIsNotInTheOrderThatIsFollowed()
    {
        using var app = await StartAsync(isFollowed: true);
        app.Settings.Save(settings => settings with { Outputs = settings.Outputs with { Order = [TestApp.Choose(TestApp.Cable), .. settings.Outputs.Order] } });

        await ChangeDevicesAsync(app, Speakers with { IsDefault = true }, TestApp.Cable, Headset);
        await LookAsync(app);

        Assert.Equal(Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task TurningItOffEndsIt()
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        Assert.True(app.Services.Outputs.IsWaitingForQuiet);

        app.Settings.Save(settings => settings with { Outputs = settings.Outputs with { Followed = false } });

        Assert.False(app.Services.Outputs.IsWaitingForQuiet);
        await LookAsync(app);
        Assert.Empty(app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task ADeviceThatOthersHearByNowIsNotSwitchedTo()
    {
        using var app = await StartAsync();

        // Windows is still being asked what it uses.
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        app.Services.Audio.SelectDevice(EndpointRole.Others, Speakers);
        await SettleAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Equal(Headphones.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal("Windows did not switch to Speakers. You can choose the output in the sound settings of Windows.", app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task WhatTheUserHearsDoesNotGoToADeviceThatOthersHearByNow()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.Hold = new();

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 1);
        app.Services.Audio.SelectDevice(EndpointRole.Others, Speakers);
        hold.SetResult();
        await SettleAsync(app);

        Assert.Equal(Headphones.Id, app.Settings.Current.Audio.Me!.DeviceId);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HearingOneselfIsOffInTheVerySaveThatHasTheNewDevice(bool isSliderMoving)
    {
        using var app = await StartAsync();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        if (!isSliderMoving)
        {
            app.Services.Audio.SaveSliders();
        }

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);
        await app.Settings.FlushAsync();

        Assert.Equal(0, app.Store.Saved.First(saved => saved.Audio.Me!.DeviceId == Speakers.Id).Audio.MicrophoneMix.Me);
        app.Services.Audio.SaveSliders();
        await app.Settings.FlushAsync();
        Assert.Equal(0, app.Store.Stored.Audio.MicrophoneMix.Me);

        // The engine silences it before the device changes.
        var calls = app.Engine.Calls.ToList();
        Assert.True(calls.IndexOf("Send Microphone Me 0") < calls.FindLastIndex(call => call.StartsWith("Configure", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task HearingOneselfThatWasJustTurnedDownIsOffInThatSaveToo()
    {
        using var app = await StartAsync();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        app.Services.Audio.SaveSliders();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 0);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);
        await app.Settings.FlushAsync();

        Assert.Equal(0, app.Store.Saved.First(saved => saved.Audio.Me!.DeviceId == Speakers.Id).Audio.MicrophoneMix.Me);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HalfASwitchIsASwitchAndTheUserIsTold(bool isPageShown)
    {
        using var app = await StartAsync();
        string? answer = null;
        app.Services.Outputs.Answered += (_, text) => answer = text;
        app.WindowsOutput.AfterChange = now => now with { Communications = Headphones.Id };

        app.Services.Outputs.SwitchTo(Speakers.Id, isPageShown ? OutputReason.Page : OutputReason.Elsewhere);
        await SettleAsync(app);

        Assert.Single(app.WindowsOutput.Changes);
        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
        Assert.Equal(Speakers.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal(NotAll, app.Services.Notices.Text);
        Assert.Equal(isPageShown ? null : "Speakers", answer);
    }

    [AvaloniaFact]
    public async Task HalfASwitchDoesNotHideThatHearingOneselfIsOff()
    {
        using var app = await StartAsync();
        app.Services.Audio.SetSend(EngineChannel.Microphone, AudioOutputs.Me, 1);
        app.WindowsOutput.AfterChange = now => now with { Console = Headphones.Id };

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);

        Assert.StartsWith("Your output is Speakers now. \"Hear yourself\" is off", app.Services.Notices.Text, StringComparison.Ordinal);
        Assert.EndsWith(NotAll, app.Services.Notices.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ASwitchThatOnlyBeganIsNoneButItIsNotSaidThatNothingChanged()
    {
        using var app = await StartAsync();
        string? answer = null;
        app.Services.Outputs.Answered += (_, text) => answer = text;
        app.WindowsOutput.Refuses = true;
        app.WindowsOutput.AfterChange = now => now with { Console = Speakers.Id };

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Elsewhere);
        await SettleAsync(app);

        Assert.Equal(Headphones.Id, app.Services.Outputs.CurrentId);
        Assert.Equal(Headphones.Id, app.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal(NotAll, app.Services.Notices.Text);
        Assert.Equal("Only partly switched", answer);
    }

    [AvaloniaFact]
    public async Task TheHotkeyGoesOnFromWhatWindowsHasNow()
    {
        using var app = await StartAsync();

        // Somebody chose the speakers in Windows, and the app has not seen it yet.
        app.Catalog.Devices = [.. app.Catalog.Devices.Select(device => device with { IsDefault = device.Id == Speakers.Id, IsDefaultForCalls = device.Id == Speakers.Id })];
        await app.Services.Outputs.SwitchToNextAsync();
        await SettleAsync(app);

        Assert.Equal(Headset.Id, app.Services.Outputs.CurrentId);
    }

    [AvaloniaFact]
    public async Task EachPressCountsAlsoWhileWindowsIsAsked()
    {
        using var app = await StartAsync();
        var answers = new List<string>();
        app.Services.Outputs.Answered += (_, text) => answers.Add(text);
        app.Services.Hotkeys.Set(HotkeyAction.SwitchOutput, HotkeySetting.For(Chord.Parse("F8")));
        var hold = app.WindowsOutput.HoldRead = new();

        Press(app, "F8");
        Press(app, "F8");
        hold.SetResult();
        await SettleAsync(app);

        Assert.Equal(Headset.Id, app.WindowsOutput.Main);
        Assert.Equal("Headset", answers[^1]);
    }

    [AvaloniaFact]
    public async Task AChoiceOnThePageCountsMoreThanAPressBeforeIt()
    {
        using var app = await StartAsync();
        var hold = app.WindowsOutput.HoldRead = new();

        var pressed = app.Services.Outputs.SwitchToNextAsync();
        app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);
        hold.SetResult();
        await pressed;
        await SettleAsync(app);

        Assert.Equal([Headset.Id], app.WindowsOutput.Changes.Select(change => change.Id));
    }

    [AvaloniaFact]
    public async Task APressDoesNotGuessWhatWindowsHas()
    {
        using var app = await StartAsync();
        string? answer = null;
        app.Services.Outputs.Answered += (_, text) => answer = text;
        app.WindowsOutput.FailingReads = 1;

        await app.Services.Outputs.SwitchToNextAsync();
        await SettleAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Equal("Not switched", answer);
    }

    [AvaloniaFact]
    public async Task APressReadsAListAgainThatCouldNotBeRead()
    {
        using var app = Create();
        await app.StartAsync();
        app.Catalog.IsUnavailable = true;
        string? answer = null;
        app.Services.Outputs.Answered += (_, text) => answer = text;

        await app.Services.Outputs.SwitchToNextAsync();
        Assert.Equal("Not switched", answer);

        app.Catalog.IsUnavailable = false;
        await app.Services.Outputs.SwitchToNextAsync();
        await SettleAsync(app);

        Assert.Equal("Speakers", answer);
        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
    }

    [AvaloniaFact]
    public async Task WhileTheOrderIsFollowedAListThatCouldNotBeReadIsReadAgainAFewTimes()
    {
        using var app = await StartAsync(isFollowed: true);
        app.Catalog.IsUnavailable = true;
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => !app.Services.Devices.IsRead);

        var pauses = new List<TimeSpan>();
        while (app.Services.Outputs.IsWaitingForQuiet)
        {
            pauses.Add(app.Services.Outputs.Pause);
            Assert.InRange(pauses.Count, 1, 10);
            await RereadAsync();
        }

        Assert.InRange(pauses.Count, 3, 10);
        Assert.Equal(pauses.Distinct().Order(), pauses);

        // Somebody looked at the page, and Windows is back. A headset has gone meanwhile.
        app.Catalog.IsUnavailable = false;
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        await app.Services.Devices.Load();
        Assert.Equal(app.Services.Outputs.QuietTime, app.Services.Outputs.Pause);
        await LookAsync(app);
        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);

        async Task RereadAsync()
        {
            var calls = app.Catalog.EnumerateCalls;
            app.Services.Outputs.Look();
            await TestApp.WaitUntilAsync(() => app.Catalog.EnumerateCalls > calls);
            await app.Services.Devices.Load();
        }
    }

    [AvaloniaFact]
    public async Task ADeviceForCallsThatIsGoneIsStillTheUsersChoice()
    {
        using var app = await StartAsync();
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, Headset with { IsDefaultForCalls = true });
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable);

        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);
        Assert.Equal((Speakers.Id, true, false), app.WindowsOutput.Changes[^1]);

        // It came back, and then the user wants calls with everything else.
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, TestApp.Cable, Headset with { IsDefaultForCalls = true });
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers with { IsDefault = true }, TestApp.Cable, Headset);
        app.Services.Outputs.SwitchTo(Headphones.Id, OutputReason.Page);
        await SettleAsync(app);
        Assert.Equal((Headphones.Id, true, true), app.WindowsOutput.Changes[^1]);
    }

    [AvaloniaFact]
    public async Task ADeviceForCallsThatIsGoneIsKeptWhenTheOrderSwitchesToo()
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, Headset with { IsDefaultForCalls = true });
        await LookAsync(app);
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, Monitor);
        await LookAsync(app);

        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Monitor with { IsDefault = true });
        await LookAsync(app);

        Assert.Equal([(Speakers.Id, true, false)], app.WindowsOutput.Changes);
    }

    [AvaloniaFact]
    public async Task AChoiceInWindowsDuringTheQuietTimeStays()
    {
        using var app = await StartAsync(isFollowed: true);

        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset, Monitor);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true }, Monitor);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        await LookAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Equal(Monitor.Id, app.Services.Outputs.CurrentId);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASwitchOfTheOrderIsGivenUpWhenItIsNotWantedAnyMore(bool isTurnedOff)
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true }, Monitor);
        var hold = app.WindowsOutput.HoldRead = new();
        app.Services.Outputs.Look();
        Assert.True(app.Services.Outputs.IsSwitching);

        if (isTurnedOff)
        {
            app.Settings.Save(settings => settings with { Outputs = settings.Outputs with { Followed = false } });
        }
        else
        {
            await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        }

        hold.SetResult();
        await SettleAsync(app);

        Assert.Empty(app.WindowsOutput.Changes);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsOwnSwitchIsNotTakenForAChoiceInWindows(bool isTwice)
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Headphones, Speakers, TestApp.Cable, Headset, Monitor);
        await LookAsync(app);
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        await LookAsync(app);

        // Windows has switched, twice, but the list is still the one from before. Then the headphones are back.
        (app.WindowsOutput.Refuses, app.WindowsOutput.AfterChange) = (true, _ => new(app.WindowsOutput.Changes[^1].Id, app.WindowsOutput.Changes[^1].Id));
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Page);
        await SettleAsync(app);
        if (isTwice)
        {
            app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);
            await SettleAsync(app);
        }

        (app.WindowsOutput.Refuses, app.WindowsOutput.AfterChange) = (false, null);
        var back = Headphones with { IsDefault = false };
        await ChangeDevicesAsync(app, back, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        await ChangeDevicesAsync(app, back, Speakers with { IsDefault = true }, TestApp.Cable, Headset, Monitor);
        if (isTwice)
        {
            await ChangeDevicesAsync(app, back, Speakers, TestApp.Cable, Headset with { IsDefault = true }, Monitor);
        }

        await LookAsync(app);

        Assert.Equal(isTwice ? [Speakers.Id, Headset.Id, Headphones.Id] : [Speakers.Id, Headphones.Id], app.WindowsOutput.Changes.Select(change => change.Id));
    }

    [AvaloniaFact]
    public async Task ASwitchByHandCountsWhileItRuns()
    {
        using var app = await StartAsync(isFollowed: true);
        app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);
        await SettleAsync(app);
        await LookAsync(app);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        await LookAsync(app);

        // The order wants the headphones.
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Outputs.SwitchTo(Speakers.Id, OutputReason.Elsewhere);
        app.Services.Outputs.Look();
        hold.SetResult();
        await SettleAsync(app);
        await LookAsync(app);

        Assert.Equal([Headset.Id, Speakers.Id], app.WindowsOutput.Changes.Select(change => change.Id));
    }

    [AvaloniaFact]
    public async Task APressCountsFromTheMomentItIsMade()
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true });
        var hold = app.WindowsOutput.HoldRead = new();

        // The next one after the headset, which is the last, is the first one that is connected.
        app.Settings.Save(settings => settings with
        {
            Outputs = settings.Outputs with { Order = [TestApp.Choose(Headphones), TestApp.Choose(Speakers), TestApp.Choose(Headset), TestApp.Choose(Monitor)] },
        });
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset with { IsDefault = true }, Monitor);
        var pressed = app.Services.Outputs.SwitchToNextAsync();
        app.Services.Outputs.Look();
        hold.SetResult();
        await pressed;
        await SettleAsync(app);
        await LookAsync(app);

        Assert.Equal([Monitor.Id], app.WindowsOutput.Changes.Select(change => change.Id));
    }

    [AvaloniaFact]
    public async Task TheOrderDoesNotTakeThePlaceOfAWishByHand()
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        var hold = app.WindowsOutput.Hold = new();
        app.Services.Outputs.Look();
        await TestApp.WaitUntilAsync(() => app.WindowsOutput.Changes.Count == 1);
        app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);

        // This comes after the wish, so it counts again, but only when that is done.
        await ChangeDevicesAsync(app, Headphones with { IsDefault = false }, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        app.Services.Outputs.Look();
        hold.SetResult();
        await SettleAsync(app);
        Assert.Equal([Speakers.Id, Headset.Id], app.WindowsOutput.Changes.Select(change => change.Id));
        await LookAsync(app);

        Assert.Equal([Speakers.Id, Headset.Id, Headphones.Id], app.WindowsOutput.Changes.Select(change => change.Id));
    }

    [AvaloniaFact]
    public async Task AfterARefusalByHandTheOrderHasItsSayAgain()
    {
        using var app = await StartAsync(isFollowed: true);
        await ChangeDevicesAsync(app, Speakers, TestApp.Cable, Headset, Monitor with { IsDefault = true });
        var hold = app.WindowsOutput.HoldRead = new();
        app.WindowsOutput.Refuses = true;

        app.Services.Outputs.SwitchTo(Headset.Id, OutputReason.Page);
        app.Services.Outputs.Look();
        Assert.False(app.Services.Outputs.IsWaitingForQuiet);
        hold.SetResult();
        await SettleAsync(app);

        Assert.Equal([Headset.Id], app.WindowsOutput.Changes.Select(change => change.Id));
        Assert.True(app.Services.Outputs.IsWaitingForQuiet);
        app.WindowsOutput.Refuses = false;
        await LookAsync(app);
        Assert.Equal(Speakers.Id, app.Services.Outputs.CurrentId);
    }

    private static AudioDeviceInfo Render(string name) => new($"{{0.0.0.00000000}}.{{{name}}}", name, AudioDeviceDirection.Render, 48000, 2);

    private static TestApp Create(bool isFollowed = false)
    {
        var app = new TestApp(TestApp.SetUp with
        {
            Outputs = new() { Order = [TestApp.Choose(Headphones), TestApp.Choose(Speakers), TestApp.Choose(Headset)], Followed = isFollowed },
        });
        app.Catalog.Devices = WithCalls(Headphones, Speakers, TestApp.Cable, Headset, TestApp.Microphone);

        // The tests say when the devices are quiet.
        app.Services.Outputs.QuietTime = TimeSpan.FromHours(1);
        return app;
    }

    private static async Task<TestApp> StartAsync(bool isFollowed = false)
    {
        var app = Create(isFollowed);
        await app.StartAsync();
        await app.Services.Devices.Load();
        return app;
    }

    private static async Task ChangeDevicesAsync(TestApp app, params AudioDeviceInfo[] devices)
    {
        devices = WithCalls(devices);
        app.Catalog.Devices = devices;
        app.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => app.Services.Devices.Playback.SequenceEqual(devices.Where(device => device.Direction == AudioDeviceDirection.Render)));
    }

    // Calls are on the default device, unless one is marked for them.
    private static AudioDeviceInfo[] WithCalls(params AudioDeviceInfo[] devices) =>
        devices.Any(device => device.IsDefaultForCalls) ? devices : [.. devices.Select(device => device with { IsDefaultForCalls = device.IsDefault })];

    private static Task LookAsync(TestApp app)
    {
        app.Services.Outputs.Look();
        return SettleAsync(app);
    }

    // Until the switch is done and the app has seen what Windows says about it.
    private static async Task SettleAsync(TestApp app)
    {
        await TestApp.WaitUntilAsync(() => !app.Services.Outputs.IsSwitching);
        await app.Services.Devices.Load();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(TestApp app, string chord)
    {
        app.Hotkeys.Press(chord);
        app.Hotkeys.Release(chord);
        Dispatcher.UIThread.RunJobs();
    }
}
