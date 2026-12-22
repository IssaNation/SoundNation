using Avalonia.Headless.XUnit;
using SoundNation.Audio;

namespace SoundNation.App.Tests;

public sealed class DeviceNamesTests
{
    [AvaloniaFact]
    public void ADeviceHasTheUsersNameUntilItIsTakenAway()
    {
        using var app = new TestApp();
        var names = app.Services.DeviceNames;
        Assert.Equal("Headphones (USB Audio)", names.Of("{A}", "Headphones (USB Audio)"));

        names.Set("{A}", "  Headset ");
        Assert.Equal("Headset", names.Of("{a}", "Headphones (USB Audio)"));
        Assert.Null(names.FindOwn("{B}"));

        names.Set("{a}", " ");
        Assert.Equal("Headphones (USB Audio)", names.Of("{A}", "Headphones (USB Audio)"));
        Assert.Empty(app.Services.Settings.Current.Devices);
    }

    [AvaloniaFact]
    public async Task WhatFeedsAMicrophoneIsNoOutput()
    {
        using var app = new TestApp();
        app.Catalog.Devices =
        [
            new("{1}", "Headphones", AudioDeviceDirection.Render, 48000, 2),
            new("{2}", "CABLE Input (VB-Audio Virtual Cable)", AudioDeviceDirection.Render, 48000, 2) { DeviceName = "VB-Audio Virtual Cable" },
            new("{3}", "Something", AudioDeviceDirection.Render, 48000, 2),
            new("{4}", "Microphone", AudioDeviceDirection.Capture, 48000, 1),
        ];
        app.Services.Settings.Save(settings => settings with { Audio = settings.Audio with { Others = new() { DeviceId = "{3}" } } });
        await app.Services.Devices.Load();

        Assert.Equal(["{1}"], app.Services.Devices.Outputs.Select(device => device.Id));
    }
}
