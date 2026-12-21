using SoundNation.Audio.Mixing;
using SoundNation.Audio.Wasapi;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Engine behavior that needs no audio device. Nothing here opens a stream: starting and stopping
/// are checked against stand-in sessions.
/// </summary>
public sealed class AudioEngineTests
{
    private static readonly SoundClip Clip = TestAudio.ConstantClip(100, 0.1f);
    private static readonly AudioEngineOptions Options = new() { MeDeviceId = "me", OthersDeviceId = "others" };

    // How long a stand-in waits to be released before the test fails rather than hangs.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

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

    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(201)]
    public void MicrophoneQueuesThatCannotWorkAreRejected(int milliseconds)
    {
        var options = Options with { MicrophoneQueueDuration = TimeSpan.FromMilliseconds(milliseconds) };

        Assert.Throws<ArgumentException>(options.Validate);
    }

    [Fact]
    public void TheShortestAcceptedMicrophoneQueueIsLongerThanAnOutputRequestAndAPacket()
    {
        // A 10 ms device period plus a 10 ms microphone packet, with room for jitter.
        Assert.Equal(TimeSpan.FromMilliseconds(25), AudioEngineOptions.MinMicrophoneQueueDuration);
        (Options with { MicrophoneQueueDuration = AudioEngineOptions.MinMicrophoneQueueDuration }).Validate();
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
    public async Task StartingTwiceIsRejected()
    {
        var devices = new FakeDevices();
        await using var engine = devices.CreateEngine();
        await engine.StartAsync(Options, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(Options, TestContext.Current.CancellationToken));
        Assert.True(engine.IsRunning);
        Assert.Single(devices.Sessions);
    }

    [Fact]
    public async Task AStopDuringAStartWaitsForItAndClosesWhatItOpened()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var devices = new FakeDevices();
        await using var engine = devices.CreateEngine();
        devices.HoldOpening();

        var start = engine.StartAsync(Options, cancellation);
        await devices.WaitUntilOpeningAsync();
        var stop = engine.StopAsync(cancellation);

        Assert.False(stop.IsCompleted);
        devices.ReleaseOpening();
        await start;
        await stop;

        var session = Assert.Single(devices.Sessions);
        Assert.True(session.IsDisposed);
        Assert.False(engine.IsRunning);
        Assert.Equal(0f, engine.Meters.Me.Peak);

        // The engine is not stuck: the next start opens a new session.
        await engine.StartAsync(Options, cancellation);
        Assert.True(engine.IsRunning);
        Assert.Equal(2, devices.Sessions.Count);
    }

    [Fact]
    public async Task ADisposeDuringAStartClosesWhatItOpenedBeforeItReturns()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var devices = new FakeDevices();
        var engine = devices.CreateEngine();
        devices.HoldOpening();

        var start = engine.StartAsync(Options, cancellation);
        await devices.WaitUntilOpeningAsync();
        var dispose = engine.DisposeAsync().AsTask();

        Assert.False(dispose.IsCompleted);
        devices.ReleaseOpening();
        await dispose;

        await start;
        Assert.True(Assert.Single(devices.Sessions).IsDisposed);
        Assert.False(engine.IsRunning);
        Assert.Equal(0f, engine.Meters.Me.Peak);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.StartAsync(Options, cancellation));
        Assert.Single(devices.Sessions);
    }

    [Fact]
    public async Task AStopWithACancelledTokenStillClosesTheDevicesBeforeTheNextStart()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var devices = new FakeDevices();
        await using var engine = devices.CreateEngine();
        await engine.StartAsync(Options, cancellation);
        var first = Assert.Single(devices.Sessions);
        first.HoldClosing();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.StopAsync(new CancellationToken(canceled: true)));
        Assert.False(engine.IsRunning);

        // The next start waits until the first session has closed and the meters are cleared.
        var start = engine.StartAsync(Options, cancellation);
        Assert.False(start.IsCompleted);
        first.ReleaseClosing();
        await start;

        Assert.True(first.IsDisposed);
        var second = devices.Sessions[1];
        Assert.True(second.FirstWasClosedWhenOpened);
        Assert.Equal(0f, second.MePeakWhenOpened);
        Assert.True(engine.IsRunning);
    }

    [Fact]
    public async Task AStartCancelledWhileOpeningClosesWhatItOpened()
    {
        var devices = new FakeDevices();
        await using var engine = devices.CreateEngine();
        using var cancel = new CancellationTokenSource();
        devices.HoldOpening();

        var start = engine.StartAsync(Options, cancel.Token);
        await devices.WaitUntilOpeningAsync();
        await cancel.CancelAsync();
        devices.ReleaseOpening();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.True(Assert.Single(devices.Sessions).IsDisposed);
        Assert.False(engine.IsRunning);
        Assert.Equal(0f, engine.Meters.Me.Peak);

        await engine.StartAsync(Options, TestContext.Current.CancellationToken);
        Assert.True(engine.IsRunning);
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

    private static TaskCompletionSource Released()
    {
        var released = new TaskCompletionSource();
        released.SetResult();
        return released;
    }

    /// <summary>
    /// Stands in for the devices: each start gets a <see cref="FakeSession"/>, and opening can be held
    /// up to put a stop or dispose in the middle of a start.
    /// </summary>
    private sealed class FakeDevices
    {
        private readonly TaskCompletionSource _opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<FakeSession> _sessions = [];
        private TaskCompletionSource _mayOpen = Released();

        public IReadOnlyList<FakeSession> Sessions
        {
            get
            {
                lock (_sessions)
                {
                    return [.. _sessions];
                }
            }
        }

        public AudioEngine CreateEngine() => new((_, _, meters) => Open(meters));

        public void HoldOpening() => _mayOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseOpening() => _mayOpen.SetResult();

        public Task WaitUntilOpeningAsync() => _opening.Task.WaitAsync(Timeout);

        private FakeSession Open(AudioEngineMeters meters)
        {
            _opening.TrySetResult();
            Assert.True(_mayOpen.Task.Wait(Timeout), "Opening was held for too long.");
            lock (_sessions)
            {
                var session = new FakeSession
                {
                    FirstWasClosedWhenOpened = _sessions.Count > 0 && _sessions[0].IsDisposed,
                    MePeakWhenOpened = meters.Me.Peak,
                };
                _sessions.Add(session);

                // As a running output would: the meter shows a level until the engine clears it.
                meters.Me.Update(0.5f, 480);
                return session;
            }
        }
    }

    private sealed class FakeSession : IEngineSession
    {
        private TaskCompletionSource _mayClose = Released();
        private bool _disposed;

        public bool IsDisposed => Volatile.Read(ref _disposed);

        public bool FirstWasClosedWhenOpened { get; init; }

        public float MePeakWhenOpened { get; init; }

        public void HoldClosing() => _mayClose = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseClosing() => _mayClose.SetResult();

        public void Send(in EngineCommand command, AudioOutputs outputs)
        {
        }

        public AudioEngineStatistics GetStatistics() => new() { IsRunning = true };

        public void ResetWindows()
        {
        }

        public void Dispose()
        {
            Assert.True(_mayClose.Task.Wait(Timeout), "Closing was held for too long.");
            Volatile.Write(ref _disposed, true);
        }
    }
}
