using SoundNation.Audio.Tests.Fakes;
using SoundNation.Core.Settings;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

public sealed class AudioSettingsMappingTests
{
    [Fact]
    public void SettingsNobodyChangedGiveTheEnginesDefaultsWithoutAVoice()
    {
        var configuration = new AudioSettings().ToEngineConfiguration();

        Assert.Equal(new AudioEngineConfiguration { VoiceSource = VoiceSource.None }, configuration);
        configuration.Validate();
    }

    [Fact]
    public void EverythingChosenArrives()
    {
        var configuration = new AudioSettings
        {
            Me = new() { DeviceId = "me", Name = "Headset" },
            Others = new() { DeviceId = "cable" },
            Microphone = new() { DeviceId = " " },
            VoiceSource = VoiceSourceChoice.External,
            AllowedFeedbackPair = new() { MicrophoneDeviceId = "mic", OthersDeviceId = "cable" },
            BufferMilliseconds = 60,
            MicrophoneQueueMilliseconds = 80,
        }.ToEngineConfiguration();

        Assert.Equal(
            new AudioEngineConfiguration
            {
                Me = EndpointSelection.Device("me", "Headset"),
                Others = EndpointSelection.Device("cable"),
                VoiceSource = VoiceSource.External,
                AllowMicrophoneFromOthersDevice = new("mic", "cable"),
                BufferDuration = TimeSpan.FromMilliseconds(60),
                MicrophoneQueueDuration = TimeSpan.FromMilliseconds(80),
            },
            configuration);
    }

    [Fact]
    public void NoVoiceAndHalfAnApprovalAreKeptAsNone()
    {
        var configuration = new AudioSettings
        {
            VoiceSource = VoiceSourceChoice.None,
            AllowedFeedbackPair = new() { OthersDeviceId = "cable" },
        }.ToEngineConfiguration();

        Assert.Equal(VoiceSource.None, configuration.VoiceSource);
        Assert.Null(configuration.AllowMicrophoneFromOthersDevice);
    }

    [Fact]
    public async Task ChannelsPlayAtTheirLevelsAndTheMicrophoneStartsMuted()
    {
        await using var bench = new EngineBench();
        bench.Engine.SetChannels(new() { Channels = new() { Sounds = new() { Level = 0.5, Me = 0, Others = 0.5 } } });
        await bench.StartAsync();
        bench.Engine.PlaySound(TestAudio.ConstantClip(48_000, 0.4f));

        // The voice would add 0.3; the sound alone is 0.4 at a quarter.
        Assert.Equal(0.1f, bench.Run(30, voice: 0.3f)[^1], 4);
        Assert.Equal(0f, bench.System.Render(Headphones).Pump()[^1]);

        bench.Engine.SetChannels(new() { Channels = new() { Microphone = new() { Muted = false }, Sounds = new() { Muted = true } } });
        Assert.Equal(0.3f, bench.Run(30, voice: 0.3f)[^1], 2);
    }
}
