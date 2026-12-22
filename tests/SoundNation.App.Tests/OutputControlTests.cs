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
