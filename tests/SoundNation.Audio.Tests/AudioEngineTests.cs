using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Starting, stopping and the checks on every argument.
/// </summary>
public sealed class AudioEngineTests
{
    private static readonly SoundClip Clip = TestAudio.ConstantClip(100, 0.1f);

    [Fact]
    public async Task AStoppedEngineRefusesSoundsAndChanges()
    {
        await using var engine = new AudioEngine();
        var cancellation = TestContext.Current.CancellationToken;

        Assert.Equal(new PlayResult(VoiceId.None, AudioOutputs.None, PlayRefusal.EngineStopped), engine.PlaySound(Clip));
        engine.StopSound(new VoiceId(5));
        engine.StopAllSounds();
        await engine.StopAsync(cancellation);

        Assert.Throws<InvalidOperationException>(() => engine.SetVoiceSource(VoiceSource.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ConfigureAsync(Configuration, cancellation));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.None, cancellation));
        Assert.False(engine.IsRunning);
    }

    [Fact]
    public async Task StatisticsBeforeAStartAreEmpty()
    {
        await using var engine = new AudioEngine();

        var statistics = engine.GetStatistics();
        engine.ResetMinMaxStatistics();
        engine.ResetStatistics();

        Assert.False(statistics.IsRunning);
        Assert.Equal(0, statistics.GlitchCount);
        Assert.Equal(0, engine.GlitchCount);
        Assert.Equal(EndpointState.Off, engine.GetEndpointStatus(EndpointRole.Others).State);
        Assert.Equal(VoiceBusState.Off, statistics.VoiceBus.State);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(16.5f)]
    public async Task GainsOutsideZeroToSixteenAreRejected(float gain)
    {
        await using var engine = new AudioEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.PlaySound(Clip, new PlayOptions { Gain = gain }));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.PlaySound(Clip, new PlayOptions { MeSend = gain }));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.PlaySound(Clip, new PlayOptions { OthersSend = gain }));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetSoundGain(new VoiceId(1), gain));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetChannelLevel(EngineChannel.Sounds, gain));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Me, gain));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(2001)]
    public async Task FadesOutOfRangeAreRejected(int milliseconds)
    {
        await using var engine = new AudioEngine();
        var fade = TimeSpan.FromMilliseconds(milliseconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.StopSound(new VoiceId(1), fade));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.StopAllSounds(fade));
    }

    [Fact]
    public async Task UnknownValuesAreRejected()
    {
        await using var engine = new AudioEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetSendLevel(EngineChannel.Sounds, (AudioOutputs)4, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetChannelMuted((EngineChannel)7, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetVoiceSource((VoiceSource)7));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.RetryEndpoint((EndpointRole)7));
        Assert.Throws<ArgumentNullException>(() => engine.PlaySound(null!));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(501)]
    public async Task BufferDurationsOutOfRangeAreRejected(int milliseconds)
    {
        await using var engine = new AudioEngine();
        var configuration = Configuration with { BufferDuration = TimeSpan.FromMilliseconds(milliseconds) };

        await Assert.ThrowsAsync<ArgumentException>(() => engine.StartAsync(configuration, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(24)]
    [InlineData(201)]
    public void MicrophoneQueuesThatCannotWorkAreRejected(int milliseconds)
    {
        var configuration = Configuration with { MicrophoneQueueDuration = TimeSpan.FromMilliseconds(milliseconds) };

        Assert.Throws<ArgumentException>(configuration.Validate);
    }

    [Fact]
    public void TheShortestAcceptedMicrophoneQueueIsLongerThanAnOutputRequestAndAPacket()
    {
        // A 10 ms device period plus a 10 ms microphone packet, with room for jitter.
        Assert.Equal(TimeSpan.FromMilliseconds(25), AudioEngineConfiguration.MinMicrophoneQueueDuration);
        (Configuration with { MicrophoneQueueDuration = AudioEngineConfiguration.MinMicrophoneQueueDuration }).Validate();
    }

    [Fact]
    public void TheDefaultsAreTheDocumentedOnes()
    {
        var configuration = new AudioEngineConfiguration();

        Assert.Equal(AudioEngineConfiguration.DefaultBufferDuration, configuration.BufferDuration);
        Assert.Equal(AudioEngineConfiguration.DefaultMicrophoneQueueDuration, configuration.MicrophoneQueueDuration);
        Assert.True(configuration.Me.IsNone && configuration.Others.IsNone && configuration.Microphone.IsNone);
        Assert.Equal(VoiceSource.Microphone, configuration.VoiceSource);
        configuration.Validate();
    }

    [Fact]
    public async Task UnknownDevicesAreAStateAndNotAnException()
    {
        // On the real Windows, with or without the audio service: either way nothing is opened.
        await using var engine = new AudioEngine();
        var unknown = EndpointSelection.Device("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}", "Gone");

        await engine.StartAsync(new AudioEngineConfiguration { Me = unknown, Others = unknown }, TestContext.Current.CancellationToken);

        Assert.True(engine.IsRunning);
        var status = engine.GetEndpointStatus(EndpointRole.Me);
        Assert.NotEqual(EndpointState.Running, status.State);
        Assert.NotEqual(EndpointProblem.None, status.Problem);
        Assert.Equal("Gone", status.DeviceName);
        Assert.Equal(EndpointProblem.NotSelected, engine.GetEndpointStatus(EndpointRole.Microphone).Problem);
        Assert.Equal(PlayRefusal.NoOutput, engine.PlaySound(Clip).Refusal);
    }

    [Fact]
    public async Task ADisposedEngineCannotStart()
    {
        var bench = new EngineBench();
        await bench.DisposeAsync();
        await bench.DisposeAsync();

        Assert.True(bench.System.IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StartingTwiceIsRejected()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken));

        Assert.True(bench.Engine.IsRunning);
        Assert.Equal(3, bench.System.OpenCalls);
    }

    [Fact]
    public async Task AStopClosesEverythingAndTheEngineCanStartAgain()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Engine.PlaySound(TestAudio.ConstantClip(48000, 0.5f));
        bench.Run(10, voice: 0.5f);
        Assert.NotEqual(0f, bench.Engine.Meters.Me.Peak);

        await bench.Engine.StopAsync(TestContext.Current.CancellationToken);
        await bench.SettleAsync();

        Assert.False(bench.Engine.IsRunning);
        Assert.All(bench.System.Streams, stream => Assert.True(stream.IsDisposed));
        Assert.All(Enum.GetValues<EndpointRole>(), role => Assert.Equal(EndpointState.Off, bench.StateOf(role)));
        Assert.Equal(0f, bench.Engine.Meters.Me.Peak);
        Assert.Equal(0f, bench.Engine.Meters.Voice.Peak);
        Assert.Equal(VoiceEndReason.EngineStopped, Assert.Single(bench.Events).Reason);
        Assert.Equal(11, bench.Engine.GetStatistics().Me.Callbacks);

        await bench.StartAsync();
        Assert.Equal(6, bench.System.Streams.Count);
        Assert.Equal(1, bench.Engine.GetStatistics().Me.Callbacks);
    }

    [Fact]
    public async Task AStopDuringAStartClosesWhatItOpened()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var bench = new EngineBench();
        bench.HeadphonesDevice.OpenGate.Hang();
        var start = bench.Engine.StartAsync(Configuration, cancellation);
        await WaitUntilAsync(() => bench.HeadphonesDevice.OpenGate.IsBlocking, "Nothing was opened.");

        var stop = bench.Engine.StopAsync(cancellation);
        Assert.False(stop.IsCompleted);
        bench.HeadphonesDevice.OpenGate.Release();
        await start;
        await stop;

        Assert.False(bench.Engine.IsRunning);
        Assert.All(bench.System.Streams, stream => Assert.True(stream.IsDisposed));
    }

    [Fact]
    public async Task ACancelledStartClosesWhatItOpened()
    {
        await using var bench = new EngineBench();
        using var cancel = new CancellationTokenSource();
        bench.HeadphonesDevice.OpenGate.Hang();
        var start = bench.Engine.StartAsync(Configuration, cancel.Token);
        await WaitUntilAsync(() => bench.HeadphonesDevice.OpenGate.IsBlocking, "Nothing was opened.");

        await cancel.CancelAsync();
        bench.HeadphonesDevice.OpenGate.Release();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.False(bench.Engine.IsRunning);
        Assert.All(bench.System.Streams, stream => Assert.True(stream.IsDisposed));
        await bench.StartAsync();
        Assert.True(bench.Engine.IsRunning);
    }

    [Fact]
    public async Task AStopWithACancelledTokenStillClosesTheDevicesBeforeTheNextStart()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.HeadphonesDevice.CloseGate.Hang();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bench.Engine.StopAsync(new CancellationToken(canceled: true)));
        var start = bench.Engine.StartAsync(Configuration, TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => bench.HeadphonesDevice.CloseGate.IsBlocking, "The headphones were not closed.");
        Assert.False(start.IsCompleted);
        Assert.Single(bench.System.StreamsOf(Headphones));
        bench.HeadphonesDevice.CloseGate.Release();
        await start;

        Assert.Equal([true, false], bench.System.StreamsOf(Headphones).Select(stream => stream.IsDisposed));
    }

    [Fact]
    public async Task AHandlerThatThrowsDoesNotStopTheEvents()
    {
        await using var bench = new EngineBench();
        bench.Engine.EndpointStatusChanged += (_, _) => throw new InvalidOperationException("A bad handler.");

        await bench.StartAsync();

        Assert.Equal(3, bench.Statuses.Count(status => status.State == EndpointState.Running));
    }
}
