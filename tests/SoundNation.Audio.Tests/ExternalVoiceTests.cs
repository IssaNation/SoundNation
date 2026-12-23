using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Audio.VoiceInput;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// A voice changer between the microphone and what others hear: healthy, late, stuck and misbehaving.
/// </summary>
public sealed class ExternalVoiceTests
{
    private const float Spoken = 0.4f;
    private const float Changed = Spoken * FakeVoiceTransport.Gain;

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(50)]
    public async Task AHealthyVoiceChangerPlaysWithoutAGapWhateverItsChunkSize(int chunkBlocks)
    {
        // The first chunk is done at once, and later ones take anything that the declared delay leaves them.
        var transport = new FakeVoiceTransport(chunkBlocks) { ProcessingTicks = chunk => chunk * 3 % 6 };
        await using var bench = await StartAsync(transport);

        var heard = bench.Run(2000, Spoken);

        // From the first sound on (the queue fades in over 5 ms), it never dips.
        var start = Array.FindIndex(heard, sample => sample != 0f);
        Assert.InRange(start / 2 / Block, chunkBlocks, chunkBlocks + 12);
        Assert.All(heard[(start + 1000)..], sample => Assert.Equal(Changed, sample, 3));
        var statistics = bench.Engine.GetStatistics();
        var bus = statistics.VoiceBus;
        Assert.Equal((0L, 0L, 0L, 0L), (bus.MissingBlocks, bus.Gaps, bus.Resyncs, bus.Stalls));
        Assert.Equal((0L, 0L, 0L), (bus.LateBlocks, bus.StaleBlocks, bus.InputBlocksDropped));
        Assert.Equal(VoiceBusState.ExternalRunning, bus.State);
        Assert.Equal(ExternalSourceHealth.Ready, bus.Health);
        Assert.InRange(bus.LatencyMilliseconds, transport.Delay.TotalMilliseconds, transport.Delay.TotalMilliseconds + 20);
        Assert.Equal(0, statistics.GlitchCount);
        Assert.Empty(bench.Events);
    }

    [Fact]
    public async Task AStuckVoiceChangerIsSilentAndRecoversInANewSession()
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 10);
        await using var bench = await StartAsync(transport);
        bench.Run(100, Spoken);

        transport.IsFrozen = true;
        bench.Run(40, Spoken);
        var during = bench.Run(60, Spoken);
        await bench.SettleAsync();

        // Silent, and above all not the unchanged voice.
        Assert.Equal(0f, TestAudio.Peak(during));
        Assert.Equal(EngineEventKind.VoiceBusStalled, Assert.Single(bench.Events).Kind);
        Assert.Equal(VoiceBusState.ExternalStalled, bench.Engine.GetStatistics().VoiceBus.State);

        transport.IsFrozen = false;
        bench.Run(40, Spoken);
        var after = bench.Run(100, Spoken);
        await bench.AdvanceAsync(TimeSpan.FromMilliseconds(50));

        Assert.All(after, sample => Assert.Equal(Changed, sample, 3));
        Assert.Equal([EngineEventKind.VoiceBusStalled, EngineEventKind.VoiceBusRecovered], bench.Events.Select(raised => raised.Kind));
        var statistics = bench.Engine.GetStatistics();
        Assert.Equal((1L, 0L), (statistics.VoiceBus.Stalls, statistics.VoiceBus.Gaps));
        Assert.Equal(0, statistics.GlitchCount);
    }

    [Fact]
    public async Task LostBlocksAreAGapAndAGlitchButTheTimingStays()
    {
        var transport = new FakeVoiceTransport { Alter = (header, _) => header.Sequence is >= 100 and < 105 ? null : header };
        await using var bench = await StartAsync(transport);

        bench.Run(90, Spoken);
        var latency = bench.Engine.GetStatistics().VoiceBus.LatencyMilliseconds;
        bench.Run(200, Spoken);

        var statistics = bench.Engine.GetStatistics();
        Assert.Equal((5L, 1L, 0L), (statistics.VoiceBus.MissingBlocks, statistics.VoiceBus.Gaps, statistics.VoiceBus.Stalls));
        Assert.Equal(1, statistics.GlitchCount);
        Assert.Equal(latency, statistics.VoiceBus.LatencyMilliseconds, 3);
        Assert.Empty(bench.Events);
    }

    [Fact]
    public async Task BlocksThatComeTooLateAreDroppedRatherThanDelayingEverything()
    {
        var transport = new FakeVoiceTransport { ProcessingTicks = chunk => chunk is >= 100 and < 105 ? 8 : 1 };
        await using var bench = await StartAsync(transport);

        bench.Run(300, Spoken);

        var bus = bench.Engine.GetStatistics().VoiceBus;
        Assert.InRange(bus.LateBlocks, 1, 10);
        Assert.Equal(bus.MissingBlocks, bus.LateBlocks);

        // One hiccup is one glitch: the blocks that had missed their time are not also excess.
        Assert.Equal((1L, 0L), (bus.Gaps, bus.Resyncs));
        Assert.Equal(1, bench.Engine.GlitchCount);
        Assert.InRange(bus.LatencyMilliseconds, 60, 80);
    }

    [Fact]
    public async Task AVoiceChangerThatNeverAnswersIsReportedOnce()
    {
        var transport = new FakeVoiceTransport { Delay = TimeSpan.FromMilliseconds(500), IsFrozen = true };
        await using var bench = await StartAsync(transport);

        // It has the delay it declared plus two seconds.
        Assert.Equal(0f, TestAudio.Peak(bench.Run(245, Spoken)));
        await bench.SettleAsync();
        Assert.Empty(bench.Events);
        Assert.Equal(0f, TestAudio.Peak(bench.Run(500, Spoken)));
        await bench.SettleAsync();

        Assert.Equal(EngineEventKind.VoiceBusNotResponding, Assert.Single(bench.Events).Kind);
        var bus = bench.Engine.GetStatistics().VoiceBus;
        Assert.Equal(VoiceBusState.ExternalStalled, bus.State);
        Assert.True(bus.InputBlocksDropped > 0, "The input queue holds two seconds; the rest is dropped.");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    [InlineData(400)]
    public async Task OneThatWasStuckFromTheStartDoesNotPlayWhatWasSaidMeanwhile(int stuckTicks)
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 10) { IsFrozen = true };
        await using var bench = await StartAsync(transport);
        bench.Run(stuckTicks - 60, 0.8f);
        bench.Run(60, Spoken);

        transport.IsFrozen = false;
        var heard = bench.Run(100, Spoken);
        await bench.AdvanceAsync(TimeSpan.FromMilliseconds(50));

        Assert.InRange(TestAudio.Peak(heard), Changed - 0.001f, Changed + 0.001f);
        Assert.Equal(Changed, heard[^1], 3);
        var statistics = bench.Engine.GetStatistics();
        Assert.InRange(statistics.VoiceBus.LatencyMilliseconds, 100, 200);
        Assert.Equal(0, statistics.GlitchCount);
        EngineEventKind[] expected = stuckTicks > 250 ? [EngineEventKind.VoiceBusNotResponding, EngineEventKind.VoiceBusRecovered] : [];
        Assert.Equal(expected, bench.Events.Select(raised => raised.Kind));
    }

    [Fact]
    public async Task OneThatIsAlwaysSlowerThanItSaysIsReportedAndNotHeard()
    {
        var transport = new FakeVoiceTransport { Delay = TimeSpan.FromMilliseconds(100), ProcessingTicks = _ => 50 };
        await using var bench = await StartAsync(transport);

        Assert.Equal(0f, TestAudio.Peak(bench.Run(1000, Spoken)));
        await bench.SettleAsync();

        Assert.Equal(EngineEventKind.VoiceBusNotResponding, Assert.Single(bench.Events).Kind);
        Assert.Equal(VoiceBusState.ExternalStalled, bench.Engine.GetStatistics().VoiceBus.State);
    }

    [Fact]
    public async Task WhatWasOnItsWayWhenThePcWentToSleepIsNotHeardWhenItWakes()
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 20);
        await using var bench = await StartAsync(transport);
        bench.Run(105, 0.8f);

        bench.Time.Advance(TimeSpan.FromHours(1));
        bench.Tick(Spoken);
        var heard = bench.Run(100, Spoken);

        Assert.InRange(TestAudio.Peak(heard), Changed - 0.001f, Changed + 0.001f);
        Assert.Equal(1, bench.Engine.GlitchCount);
    }

    [Fact]
    public async Task ASessionThatBeginsALittleLateKeepsThatDelay()
    {
        // The first chunk takes 30 ms more than the delay allows, which is not enough to begin again.
        var transport = new FakeVoiceTransport(chunkBlocks: 10) { ProcessingTicks = chunk => chunk < 1 ? 8 : 1 };
        await using var bench = await StartAsync(transport);

        bench.Run(200, Spoken);

        var statistics = bench.Engine.GetStatistics();
        Assert.InRange(statistics.VoiceBus.LatencyMilliseconds, transport.Delay.TotalMilliseconds + 20, transport.Delay.TotalMilliseconds + 50);
        Assert.Equal((0L, 0L), (statistics.VoiceBus.Resyncs, statistics.VoiceBus.Gaps));
        Assert.Equal(0, statistics.GlitchCount);
    }

    [Fact]
    public async Task AStallIsReportedAlsoWhenTheMicrophoneWasRunningBeforeItWasUsed()
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 10);
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync();
        bench.Run(10);
        await bench.SettleAsync();

        bench.Engine.SetVoiceSource(VoiceSource.External);
        await bench.SettleAsync();
        bench.Run(70, Spoken);
        transport.IsFrozen = true;
        bench.Run(60, Spoken);
        await bench.AdvanceAsync(TimeSpan.FromMilliseconds(50));

        Assert.Equal(EngineEventKind.VoiceBusStalled, Assert.Single(bench.Events).Kind);
    }

    [Fact]
    public async Task OutputThatIsNotMarkedAsTheSessionsStartIsNeverHeard()
    {
        // A voice changer that ignores the mark may still have old speech in its history.
        var transport = new FakeVoiceTransport { Alter = (header, _) => header with { Marks = VoiceBlockMarks.None } };
        await using var bench = await StartAsync(transport);

        Assert.Equal(0f, TestAudio.Peak(bench.Run(200, Spoken)));

        Assert.True(bench.Engine.GetStatistics().VoiceBus.StaleBlocks > 100);
    }

    [Fact]
    public async Task OutputOfAnotherSessionOrVersionIsDropped()
    {
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport);
        bench.Run(50, Spoken);

        transport.Alter = (header, _) => header with { Session = header.Session - 1 };
        bench.Run(50, Spoken);
        Assert.Equal(0f, TestAudio.Peak(bench.Run(5, Spoken)));

        transport.Alter = (header, _) => header with { Version = 9 };
        Assert.Equal(0f, TestAudio.Peak(bench.Run(50, Spoken)));
    }

    [Fact]
    public async Task ValuesThatAreNotNumbersAreSilencedAndHugeOnesAreCut()
    {
        var transport = new FakeVoiceTransport
        {
            Alter = (header, samples) =>
            {
                Array.Fill(samples, header.Sequence % 2 == 0 ? float.NaN : float.PositiveInfinity);
                samples[7] = 1e30f;
                return header;
            },
        };
        await using var bench = await StartAsync(transport);
        bench.Engine.SetChannelLevel(EngineChannel.Microphone, 0.01f);

        var heard = bench.Run(100, Spoken);

        Assert.All(heard, sample => Assert.True(float.IsFinite(sample)));
        Assert.InRange(TestAudio.Peak(heard), 0.02f, 0.06f);
    }

    [Fact]
    public async Task NothingIsSentWhileMuted()
    {
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport);
        bench.Run(50, Spoken);

        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        bench.Run(2, Spoken);
        var received = transport.Received.Count;
        bench.Run(400, Spoken);
        await bench.SettleAsync();

        Assert.Equal(received, transport.Received.Count);
        Assert.Empty(bench.Events);

        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);
        bench.Run(30, Spoken);
        var first = transport.Received[received];
        Assert.Equal((VoiceBlockMarks.SessionStart, 0L), (first.Marks, first.Sequence));
        Assert.Equal(Changed, bench.Tick(Spoken)[^1], 3);
    }

    [Fact]
    public async Task InputBlocksCarryTheTimeTheirFirstSampleWasRecorded()
    {
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport);

        bench.Run(20, Spoken);

        var last = transport.Received[^1];
        Assert.Equal(AudioClock.Now(bench.Time) - AudioClock.FromFrames(Block), last.CaptureTime);
        Assert.Equal(transport.Received.Count - 1, last.Sequence);
        Assert.Equal(transport.Link!.Session, last.Session);
    }

    [Fact]
    public async Task WithoutAVoiceChangerTheMicrophoneIsNotEvenOpened()
    {
        await using var bench = new EngineBench();

        await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External });

        Assert.Equal((EndpointState.Off, EndpointProblem.VoiceSourceNone), (bench.StateOf(EndpointRole.Microphone), bench.ProblemOf(EndpointRole.Microphone)));
        Assert.Equal(VoiceBusState.ExternalMissing, bench.Engine.GetStatistics().VoiceBus.State);

        bench.Engine.SetExternalVoiceTransport(new FakeVoiceTransport());
        await bench.SettleAsync();
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));

        bench.Engine.SetVoiceSource(VoiceSource.None);
        await bench.SettleAsync();
        Assert.Equal(EndpointProblem.VoiceSourceNone, bench.ProblemOf(EndpointRole.Microphone));
        Assert.True(bench.System.Capture(Microphone).IsDisposed);
        Assert.Equal(VoiceBusState.Off, bench.Engine.GetStatistics().VoiceBus.State);
    }

    [Fact]
    public async Task ItIsConnectedOnlyWhileItIsUsed()
    {
        var transport = new FakeVoiceTransport();
        await using var bench = new EngineBench();
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync();
        Assert.Equal(0, transport.Connects);

        bench.Engine.SetVoiceSource(VoiceSource.External);
        await bench.SettleAsync();
        Assert.Equal((1, 0), (transport.Connects, transport.Disconnects));

        await bench.Engine.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal((1, 1), (transport.Connects, transport.Disconnects));
        Assert.False(transport.Link!.TryWriteOutput(default, new float[Block]));
    }

    [Fact]
    public async Task OneThatCannotConnectLeavesTheVoiceSilentAndSaysWhy()
    {
        var transport = new FakeVoiceTransport { ConnectError = new InvalidOperationException("No helper.") };
        await using var bench = await StartAsync(transport);

        Assert.Equal(0f, TestAudio.Peak(bench.Run(50, Spoken)));

        var bus = bench.Engine.GetStatistics().VoiceBus;
        Assert.Equal((VoiceBusState.ExternalMissing, ExternalSourceHealth.Failed, "No helper."), (bus.State, bus.Health, bus.HealthDetail));
    }

    [Fact]
    public async Task OneThatWillNotDisconnectIsCutOff()
    {
        var stuck = new FakeVoiceTransport();
        await using var bench = await StartAsync(stuck);
        bench.Run(50, Spoken);
        stuck.DisconnectGate.Hang();
        var next = new FakeVoiceTransport();

        bench.Engine.SetExternalVoiceTransport(next);
        await WaitUntilAsync(() => stuck.DisconnectGate.IsBlocking, "It was not disconnected.");
        Assert.Equal(0, next.Connects);
        bench.Time.Advance(TimeSpan.FromSeconds(2));
        await bench.SettleAsync();

        Assert.Equal(1, next.Connects);
        Assert.NotSame(stuck.Link, next.Link);
        Assert.False(stuck.Link!.TryWriteOutput(default, new float[Block]));
        Assert.False(stuck.Link.TryReadInput(out _, new float[Block]));
        stuck.DisconnectGate.Release();
    }

    [Fact]
    public async Task ItGetsANewLinkWhenAMicrophoneWasAbandoned()
    {
        // The stuck capture thread may be writing into the old link's queue at any moment.
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport);
        var link = transport.Link;
        bench.MicrophoneDevice.CloseGate.Hang();
        bench.System.Capture(Microphone).Lose();
        await WaitUntilAsync(() => bench.MicrophoneDevice.CloseGate.IsBlocking, "The microphone was not closed.");

        bench.Time.Advance(TimeSpan.FromSeconds(5));
        await bench.SettleAsync();

        Assert.Equal(2, transport.Connects);
        Assert.NotSame(link, transport.Link);
        bench.MicrophoneDevice.CloseGate.Release();
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task ADelayThatCannotWorkLeavesTheVoiceSilentAndSaysWhy(int milliseconds)
    {
        var transport = new FakeVoiceTransport { Delay = TimeSpan.FromMilliseconds(milliseconds) };
        await using var bench = await StartAsync(transport);

        var bus = bench.Engine.GetStatistics().VoiceBus;
        Assert.Equal((VoiceBusState.ExternalMissing, ExternalSourceHealth.Failed), (bus.State, bus.Health));
        Assert.NotNull(bus.HealthDetail);
        Assert.Equal(0, transport.Connects);
    }

    [Theory]
    [InlineData(10, 1)]
    [InlineData(70, 7)]
    [InlineData(95, 10)]
    [InlineData(140, 14)]
    [InlineData(280, 28)]
    [InlineData(550, 55)]
    [InlineData(560, 56)]
    [InlineData(1000, 100)]
    public void EachBlockIsPlayedExactlyTheDelayLater(int milliseconds, int blocks)
    {
        var (time, link, bus, ring) = CreateBus(TimeSpan.FromMilliseconds(milliseconds));
        var block = new float[VoiceBlockFormat.FrameCount];
        var heard = new float[Block * AudioEngineFormat.ChannelCount];
        for (var tick = 0; tick < 2 * blocks; tick++)
        {
            Record(bus, time, 0.1f + (0.001f * tick), Block);
            Assert.True(link.TryReadInput(out var header, block));
            Assert.True(link.TryWriteOutput(header, block));

            ring.TryEnterSession((int)link.Session);
            ring.Read(heard, new long[Block]);
            Assert.Equal(tick < blocks ? 0f : 0.1f + (0.001f * (tick - blocks)), heard[^1], 5);
        }
    }

    [Fact]
    public void WhatWasSaidBeforeAndAfterAGapIsNeverInOneBlock()
    {
        var (time, link, bus, _) = CreateBus(TimeSpan.FromMilliseconds(100));
        Record(bus, time, 0.8f, Block / 2);
        time.Advance(TimeSpan.FromHours(1));
        var resumed = AudioClock.Now(time);
        Record(bus, time, Spoken, Block / 2);
        Record(bus, time, Spoken, Block / 2);

        var block = new float[VoiceBlockFormat.FrameCount];
        Assert.True(link.TryReadInput(out var header, block));
        Assert.Equal(resumed, header.CaptureTime);
        Assert.All(block, sample => Assert.Equal(Spoken, sample));
        Assert.False(link.TryReadInput(out _, block));
    }

    private static (FakeTimeProvider Time, ExternalVoiceLink Link, VoiceBus Bus, AudioRingBuffer Heard) CreateBus(TimeSpan delay)
    {
        var time = new FakeTimeProvider();
        var routing = new VoiceRouting { Source = VoiceSource.External };
        var link = new ExternalVoiceLink(routing.Session, epoch: 0, delay, time);
        routing.Link = link;
        var bus = new VoiceBus(
            routing, new MixerParameters(routing.Session, time), new PeakMeter(), time, epoch: 0, TimeSpan.Zero, TimeSpan.Zero);
        var ring = new AudioRingBuffer(AudioEngineFormat.SampleRate);
        bus.SetTarget(1, ring);
        return (time, link, bus, ring);
    }

    private static void Record(VoiceBus bus, FakeTimeProvider time, float level, int frames)
    {
        var recordedFrom = AudioClock.Now(time);
        time.Advance(TimeSpan.FromTicks(AudioClock.FromFrames(frames)));
        bus.Process(TestAudio.Constant(frames, level), recordedFrom, captureTimeValid: true);
    }

    private static async Task<EngineBench> StartAsync(FakeVoiceTransport transport)
    {
        var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External });
        return bench;
    }
}
