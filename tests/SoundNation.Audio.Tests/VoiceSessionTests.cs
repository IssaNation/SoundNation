using NAudio.CoreAudioApi;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// What was said before a mute, an unmute or a change of source is never heard after it. The loud voice
/// is what must not get out, the quiet one what was said afterwards.
/// </summary>
public sealed class VoiceSessionTests
{
    private const float Before = 0.8f;
    private const float After = 0.1f;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task AFastMuteAndUnmuteReleasesNothingSaidBefore(int mutedTicks)
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, Before);

        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        bench.Run(mutedTicks, Before);
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);

        AssertOnlyAfterIsHeard(bench);
    }

    [Fact]
    public async Task APacketRecordedAcrossTheUnmuteLosesItsFirstPart()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, Before);
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        bench.Run(5, Before);

        var recordedFrom = AudioClock.Now(bench.Time);
        bench.Time.Advance(TimeSpan.FromMilliseconds(5));
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);
        bench.Time.Advance(TimeSpan.FromMilliseconds(5));
        float[] packet = [.. TestAudio.Constant(Block / 2, Before), .. TestAudio.Constant(Block / 2, After)];
        bench.System.Capture(Microphone).Push(packet, recordedFrom);

        AssertOnlyAfterIsHeard(bench);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public async Task PacketsThatWereHeldUpAcrossTheUnmuteAreDroppedAlsoWhenSomeHaveNoTime(int packetsWithoutTime)
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, Before);
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        bench.Run(5, Before);

        // The capture thread was held up. What it hands over now was recorded before the unmute.
        const int Packets = 4;
        var recordedFrom = AudioClock.Now(bench.Time);
        bench.Time.Advance(TimeSpan.FromMilliseconds(10 * Packets));
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);
        for (var i = 0; i < Packets; i++)
        {
            var flags = i < packetsWithoutTime ? AudioClientBufferFlags.TimestampError : AudioClientBufferFlags.None;
            bench.System.Capture(Microphone).Push(TestAudio.Constant(Block, Before), recordedFrom + AudioClock.FromFrames(i * Block), flags);
        }

        AssertOnlyAfterIsHeard(bench);
    }

    [Fact]
    public async Task AMicrophoneThatNeverTellsTheTimeIsHeardOnceEverythingOldMustHaveCome()
    {
        await using var bench = new EngineBench { PacketFlags = AudioClientBufferFlags.TimestampError };
        await bench.StartAsync();
        Assert.Equal(Before, bench.Run(100, Before)[^1], 3);
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        bench.Run(5, Before);

        // The capture thread is held up for a second. The device buffer, 100 ms, has kept what was said
        // before the unmute, and as much again is still in the driver.
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);
        bench.Time.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 20; i++)
        {
            bench.System.Capture(Microphone).Push(TestAudio.Constant(Block, Before), 0, AudioClientBufferFlags.TimestampError);
        }

        AssertOnlyAfterIsHeard(bench);
    }

    [Fact]
    public void TheStartOfASessionNeverGoesBack()
    {
        var session = new VoiceSession();
        session.Begin(200);
        var first = session.Id;

        // A thread that read the clock earlier, but was held up before it began its session.
        session.Begin(100);

        Assert.Equal(200, session.StartedAt);
        Assert.NotEqual(first, session.Id);
        session.Begin(300);
        Assert.Equal(300, session.StartedAt);
    }

    [Fact]
    public void WhoeverSeesANewSessionSeesATimeAtLeastAsNew()
    {
        // Each thread begins sessions at its own, growing times. After n sessions of one thread, the time
        // must be at least that thread's n-th.
        var session = new VoiceSession();
        Parallel.For(0, 4, thread =>
        {
            for (var i = 1; i <= 50_000; i++)
            {
                var now = (i * 10L) + thread;
                session.Begin(now);
                if (session.StartedAt < now)
                {
                    Assert.Fail("The start went back.");
                }
            }
        });

        Assert.Equal(200_000, session.Id);
        Assert.Equal(500_003, session.StartedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingSaidWhileTheMicrophoneWasTurnedDownToZeroIsHeardAfterIt(bool external)
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 20);
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });
        var after = After * (external ? FakeVoiceTransport.Gain : 1f);
        Action<float>[] controls =
        [
            level => bench.Engine.SetChannelLevel(EngineChannel.Microphone, level),
            level => bench.Engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Others, level),
        ];

        foreach (var set in controls)
        {
            set(0f);
            Assert.Equal(0f, TestAudio.Peak(bench.Run(65, Before).AsSpan(4 * Block)));
            set(1f);
            var heard = bench.Run(100, After);
            Assert.InRange(TestAudio.Peak(heard), after - 0.001f, after + 0.001f);
        }
    }

    [Fact]
    public async Task OthersHearNothingThatWasSaidBeforeTheyWereConnected()
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 30);
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External, Others = EndpointSelection.None });
        bench.Run(100, Before);

        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, Configuration.Others, TestContext.Current.CancellationToken);
        await bench.SettleAsync();

        var after = After * FakeVoiceTransport.Gain;
        Assert.InRange(TestAudio.Peak(bench.Run(100, After)), after - 0.001f, after + 0.001f);
    }

    [Fact]
    public async Task AResetDropsWhatIsOnItsWay()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Run(50, Before);

        bench.Engine.ResetVoiceBus();

        AssertOnlyAfterIsHeard(bench);
        Assert.Equal(0, bench.Engine.GlitchCount);
    }

    [Fact]
    public async Task SwitchingToAVoiceChangerNeverLetsTheUnchangedVoiceThroughAndBackNeverTheChangedOne()
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 10);
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync();
        bench.Run(50, Before);

        bench.Engine.SetVoiceSource(VoiceSource.External);
        await bench.SettleAsync();
        bench.Tick(Before);
        var changed = bench.Run(60, Before);
        Assert.InRange(TestAudio.Peak(changed), (Before * FakeVoiceTransport.Gain) - 0.001f, (Before * FakeVoiceTransport.Gain) + 0.001f);

        bench.Engine.SetVoiceSource(VoiceSource.Microphone);
        await bench.SettleAsync();
        AssertOnlyAfterIsHeard(bench);

        Assert.Single(bench.System.StreamsOf(Microphone));
        Assert.Equal(0, bench.Engine.GlitchCount);
    }

    [Fact]
    public async Task AMuteWithAVoiceChangerReleasesNothingSaidBefore()
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 20);
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External });
        bench.Run(105, Before);

        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        bench.Run(2, Before);
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);

        bench.Tick(After);
        var heard = bench.Run(100, After);
        Assert.InRange(TestAudio.Peak(heard), 0.049f, 0.051f);
    }

    [Fact]
    public async Task AMutedMicrophoneStaysOpenAndSilent()
    {
        await using var bench = new EngineBench();
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        await bench.StartAsync();

        Assert.Equal(0f, TestAudio.Peak(bench.Run(50, Before)));
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));

        // The mute belongs to the engine, so a reopened microphone and output are muted from the start.
        bench.System.Capture(Microphone).Lose();
        bench.System.Render(CableInput).Lose();
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, bench.System.StreamsOf(CableInput).Count);
        Assert.Equal(0f, TestAudio.Peak(bench.Run(50, Before)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAudioThreadsAllocateNothing(bool external)
    {
        var transport = new FakeVoiceTransport();
        await using var bench = new EngineBench();
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });
        var microphone = bench.System.Capture(Microphone);
        var cable = bench.System.Render(CableInput);
        var packet = TestAudio.Constant(Block, 0.1f);
        var output = new float[2 * Block];
        var samples = new float[Block];
        var time = AudioClock.Now(bench.Time);

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                if (i % 100 == 99)
                {
                    bench.Engine.ResetVoiceBus();
                }

                microphone.Push(packet, time);
                while (transport.Link?.TryReadInput(out var header, samples) == true)
                {
                    // Nothing comes back for a while in each round, so that it stalls too.
                    if (header.Sequence is < 30 or > 50)
                    {
                        transport.Link.TryWriteOutput(header, samples);
                    }
                }

                cable.Pump(output);
            }
        });

        Assert.Equal(0, allocated);
        Assert.Equal(external, bench.Engine.GetStatistics().VoiceBus.Stalls > 0);
    }

    // The first block after a change may hold the 5 ms in which the last sample played dies away.
    private static void AssertOnlyAfterIsHeard(EngineBench bench)
    {
        bench.Tick(After);
        var heard = bench.Run(50, After);
        Assert.InRange(TestAudio.Peak(heard), After - 0.001f, After + 0.001f);
        Assert.Equal(After, heard[^1], 3);
    }
}
