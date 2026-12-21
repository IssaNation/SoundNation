namespace SoundNation.Audio.Tests;

/// <summary>
/// Engine behavior that needs no audio device. Nothing here opens a stream.
/// </summary>
public sealed class AudioEngineTests
{
    private static readonly SoundClip Clip = TestAudio.ConstantClip(100, 0.1f);

    [Fact]
    public async Task ASoundPlayedWhileStoppedIsNotStarted()
    {
        await using var engine = new AudioEngine();

        Assert.Equal(VoiceId.None, engine.PlaySound(Clip));
        Assert.False(engine.IsRunning);
    }

    [Fact]
    public async Task StoppingSoundsWhileStoppedDoesNothing()
    {
        await using var engine = new AudioEngine();

        engine.StopSound(new VoiceId(5));
        engine.StopAllSounds();
        await engine.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(engine.IsRunning);
    }

    [Fact]
    public async Task StatisticsWhileStoppedAreEmpty()
    {
        await using var engine = new AudioEngine();

        var statistics = engine.GetStatistics();
        engine.ResetMinMaxStatistics();

        Assert.False(statistics.IsRunning);
        Assert.Equal(0, statistics.GlitchCount);
        Assert.Equal(0, engine.GlitchCount);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(16.5f)]
    public async Task GainsOutsideZeroToSixteenAreRejected(float gain)
    {
        await using var engine = new AudioEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.PlaySound(Clip, gain: gain));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetChannelLevel(EngineChannel.Sounds, gain));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Me, gain));
    }

    [Fact]
    public async Task UnknownChannelsAndOutputsAreRejected()
    {
        await using var engine = new AudioEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.PlaySound(Clip, (AudioOutputs)4));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetChannelMuted((EngineChannel)7, true));
        Assert.Throws<ArgumentNullException>(() => engine.PlaySound(null!));
    }

    [Fact]
    public async Task SettingsAreAcceptedWhileStopped()
    {
        await using var engine = new AudioEngine();

        engine.SetChannelLevel(EngineChannel.Microphone, 0.5f);
        engine.SetChannelMuted(EngineChannel.Sounds, true);
        engine.SetSendLevel(EngineChannel.Sounds, AudioOutputs.Both, 2f);

        Assert.False(engine.IsRunning);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(600)]
    public async Task BufferDurationsOutOfRangeAreRejected(int milliseconds)
    {
        await using var engine = new AudioEngine();
        var options = new AudioEngineOptions
        {
            MeDeviceId = "me",
            OthersDeviceId = "others",
            BufferDuration = TimeSpan.FromMilliseconds(milliseconds),
        };

        await Assert.ThrowsAsync<ArgumentException>(() => engine.StartAsync(options, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnUnknownDeviceFailsToStartAndLeavesTheEngineStopped()
    {
        // Works with or without the Windows audio service: either way nothing can be opened.
        await using var engine = new AudioEngine();
        var options = new AudioEngineOptions
        {
            MeDeviceId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}",
            OthersDeviceId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}",
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(options, TestContext.Current.CancellationToken));
        Assert.False(engine.IsRunning);
    }

    [Fact]
    public async Task ADisposedEngineCannotStart()
    {
        var engine = new AudioEngine();
        await engine.DisposeAsync();
        var options = new AudioEngineOptions { MeDeviceId = "me", OthersDeviceId = "others" };

        await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.StartAsync(options, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TheDefaultsAreTheDocumentedOnes()
    {
        var options = new AudioEngineOptions { MeDeviceId = "me", OthersDeviceId = "others" };

        Assert.Equal(AudioEngineOptions.DefaultBufferDuration, options.BufferDuration);
        Assert.Equal(AudioEngineOptions.DefaultMicrophoneQueueDuration, options.MicrophoneQueueDuration);
        Assert.Null(options.MicrophoneDeviceId);
        options.Validate();
    }
}
