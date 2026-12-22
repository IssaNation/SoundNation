namespace SoundNation.Audio.Tests;

public sealed class KnownCablesTests
{
    private static readonly AudioDeviceInfo Input = Render("CABLE Input (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    private static readonly AudioDeviceInfo WideInput = Render("CABLE In 16ch (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    private static readonly AudioDeviceInfo Output = Capture("CABLE Output (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    private static readonly AudioDeviceInfo Mixer = Render("VoiceMeeter Input (VB-Audio VoiceMeeter VAIO)", "VB-Audio VoiceMeeter VAIO");
    private static readonly AudioDeviceInfo MixerOutput = Capture("VoiceMeeter Output (VB-Audio VoiceMeeter VAIO)", "VB-Audio VoiceMeeter VAIO");
    private static readonly AudioDeviceInfo Headset = Render("Headset (USB Headset)", "USB Headset");
    private static readonly AudioDeviceInfo HeadsetMicrophone = Capture("Microphone (USB Headset)", "USB Headset");

    [Theory]
    [InlineData("VB-Audio Virtual Cable", true, true)]
    [InlineData("2- VB-Audio Virtual Cable", true, true)]
    [InlineData("VB-Audio Cable A", true, true)]
    [InlineData("VB-Audio Cable D", true, true)]
    [InlineData("VB-Audio Hi-Fi Cable", true, true)]
    [InlineData("VB-Audio VoiceMeeter VAIO", true, false)]
    [InlineData("VB-Audio Voicemeeter AUX VAIO", true, false)]
    [InlineData("USB Headset", false, false)]
    [InlineData("USB Cable Headset", false, false)]
    [InlineData("My VB-Audio Virtual Cable", false, false)]
    [InlineData("", false, false)]
    [InlineData(null, false, false)]
    public void ACableIsKnownByTheNameItsDriverReports(string? deviceName, bool isCable, bool isPlain)
    {
        var device = Render("Whatever the user called it", deviceName);

        Assert.Equal(isCable, KnownCables.IsCable(device));
        Assert.Equal(isPlain, KnownCables.IsPlainCable(device));
    }

    [Theory]
    [InlineData("VB-Audio Virtual Cable", true)]
    [InlineData("VB-Audio VoiceMeeter VAIO", true)]
    [InlineData("Steam Streaming Microphone", true)]
    [InlineData("Steam Streaming Speakers", false)]
    [InlineData("USB Headset", false)]
    [InlineData(null, false)]
    public void WhatIsPlayedOnSomeDevicesComesOutOfAMicrophone(string? deviceName, bool expected) =>
        Assert.Equal(expected, KnownCables.FeedsMicrophone(Render("Whatever the user called it", deviceName)));

    [Fact]
    public void ANameTheUserGaveProvesNothing()
    {
        var headset = Render("CABLE Input (VB-Audio Virtual Cable)", "USB Headset");

        Assert.False(KnownCables.IsCable(headset));
        Assert.Null(KnownCables.FindRecordingEnd(headset, [headset, HeadsetMicrophone]));
    }

    [Fact]
    public void TheUsualInputOfASimpleCableIsSuggestedFirst()
    {
        Assert.Equal(Input, KnownCables.FindPlaybackEnd([Output, Headset, Mixer, WideInput, Input]));
        Assert.Equal(WideInput, KnownCables.FindPlaybackEnd([Mixer, WideInput]));
        Assert.Equal(Mixer, KnownCables.FindPlaybackEnd([Headset, Mixer]));
        Assert.Null(KnownCables.FindPlaybackEnd([Headset, HeadsetMicrophone, Output]));
    }

    [Fact]
    public void OnlyAPlainCableWithOneRecordingEndHasOneThatMayBeRecorded()
    {
        Assert.Equal(Output, KnownCables.FindRecordingEnd(Input, [Input, WideInput, HeadsetMicrophone, Output]));
        Assert.Equal(Output, KnownCables.FindRecordingEnd(WideInput, [Input, WideInput, Output]));
        Assert.Null(KnownCables.FindRecordingEnd(Input, [Input, HeadsetMicrophone]));
        Assert.Null(KnownCables.FindRecordingEnd(Input, [Input, Output, Output with { Id = "another" }]));
        Assert.Null(KnownCables.FindRecordingEnd(Headset, [Headset, HeadsetMicrophone]));
        Assert.Null(KnownCables.FindRecordingEnd(Mixer, [Mixer, MixerOutput]));
    }

    [Fact]
    public void DevicesWithoutANameAreNeverTheSame()
    {
        Assert.True(KnownCables.IsSameDevice(Headset, HeadsetMicrophone));
        Assert.False(KnownCables.IsSameDevice(Headset, Output));
        Assert.False(KnownCables.IsSameDevice(Headset with { DeviceName = null }, HeadsetMicrophone with { DeviceName = null }));
    }

    private static AudioDeviceInfo Render(string name, string? deviceName) =>
        new("render " + name, name, AudioDeviceDirection.Render, 48000, 2) { DeviceName = deviceName };

    private static AudioDeviceInfo Capture(string name, string? deviceName) =>
        new("capture " + name, name, AudioDeviceDirection.Capture, 48000, 2) { DeviceName = deviceName };
}
