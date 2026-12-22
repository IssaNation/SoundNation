using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Audio.VoiceInput;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The voice reaches only the output that may have it, only from the microphone that is selected, and an
/// output decides that when it plays. The loud voice is what must not get out.
/// </summary>
public sealed class VoicePermissionTests
{
    private const string Second = "second-microphone";
    private const float Secret = 0.9f;
    private const float Voice = 0.5f;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void AMuteFadesOutOnlyWhatWasPlayedAlsoAcrossSmallBlocks()
    {
        const int Small = 48;
        var rig = new MixerRig(targetFrames: 480);
        rig.Parameters.SetLevel(EngineChannel.Microphone, 0.5f);
        rig.Speak(2000, Voice);
        rig.Render(1000);

        // The rest of the block that is due was recorded after the mute.
        rig.Ring.Skip(rig.Ring.AvailableToRead);
        rig.Parameters.SetMuted(EngineChannel.Microphone, true);
        rig.Speak(2000, Secret);

        var last = Voice * 0.5f;
        for (var block = 0; block < 20; block++)
        {
            var heard = rig.Render(Small);
            for (var frame = 0; frame < Small; frame++)
            {
                Assert.InRange(TestAudio.Left(heard, frame), 0f, last);
                last = TestAudio.Left(heard, frame);
            }

            // From where it was, at the gain it had: 5 ms are five of these blocks.
            Assert.Equal(Math.Max(0f, 0.25f * (4 - block) / 5), last, 3);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOutputThatIsHeldUpAcrossAMutePlaysNothingSaidDuringIt(bool unmutedAgain)
    {
        // The queue is empty when the output asks for a block, and has looked at the settings.
        var rig = new MixerRig(targetFrames: 100);
        rig.Speak(490, Voice);
        rig.Render(480);
        rig.Time.Interrupt = () =>
        {
            rig.Parameters.SetMuted(EngineChannel.Microphone, true);
            rig.Speak(1000, Secret);
            if (unmutedAgain)
            {
                rig.Parameters.SetMuted(EngineChannel.Microphone, false);
            }
        };

        var heard = rig.Render(480);

        Assert.InRange(TestAudio.Peak(heard), 0f, Voice);
        Assert.Equal(0f, TestAudio.Left(heard, 479));
    }

    [Fact]
    public void AnOutputThatIsHeldUpWithABlockInItsHandDropsItWhenItIsTooOld()
    {
        var rig = new MixerRig(targetFrames: 100);
        rig.Speak(2000, Voice);
        rig.Render(480);
        rig.Speak(1000, Voice);

        // The second look at the clock is the one right before the block is played.
        rig.Time.Interrupt = () => rig.Time.Interrupt = () => rig.Time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(0f, TestAudio.Peak(rig.Render(480)));
    }

    [Theory]
    [InlineData(AudioOutputs.Others, false)]
    [InlineData(AudioOutputs.Others, true)]
    [InlineData(AudioOutputs.Me, false)]
    [InlineData(AudioOutputs.Me, true)]
    public async Task NothingSaidWhileAnOutputIsClosedIsEverHeardThereWhoeverIsHeldUp(AudioOutputs output, bool external)
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 3);
        await using var bench = await StartAsync(transport, external);
        bench.Engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Me, 1f);
        var random = new Random(1);
        var microphone = bench.System.Capture(Microphone);
        var device = bench.System.Render(output == AudioOutputs.Me ? Headphones : CableInput);
        var isMuted = false;
        float level = 1, send = 1;
        Queue<(float[] Packet, long RecordedFrom)> waiting = [];
        int captureHeldUp = 0, renderHeldUp = 0, heardBlocks = 0;
        const float Allowed = 0.1f;
        for (var tick = 0; tick < 20_000; tick++)
        {
            // Changes come in bursts, so that some follow each other within a block.
            for (var changes = random.Next(25) == 0 ? random.Next(1, 4) : 0; changes > 0; changes--)
            {
                switch (random.Next(3))
                {
                    case 0:
                        bench.Engine.SetChannelMuted(EngineChannel.Microphone, isMuted = !isMuted);
                        break;
                    case 1:
                        bench.Engine.SetChannelLevel(EngineChannel.Microphone, level = 1 - level);
                        break;
                    default:
                        bench.Engine.SetSendLevel(EngineChannel.Microphone, output, send = 1 - send);
                        break;
                }
            }

            var isOpen = !isMuted && level * send > 0;
            waiting.Enqueue((TestAudio.Constant(Block, isOpen ? Allowed : Secret), AudioClock.Now(bench.Time)));
            bench.Time.Advance(TimeSpan.FromMilliseconds(10));
            captureHeldUp = captureHeldUp > 0 ? captureHeldUp - 1 : random.Next(60) == 0 ? random.Next(60) : 0;
            renderHeldUp = renderHeldUp > 0 ? renderHeldUp - 1 : random.Next(60) == 0 ? random.Next(60) : 0;
            while (captureHeldUp == 0 && waiting.TryDequeue(out var next))
            {
                microphone.Push(next.Packet, next.RecordedFrom);
                transport.Tick();
            }

            if (renderHeldUp == 0)
            {
                var peak = TestAudio.Peak(device.Pump());
                Assert.InRange(peak, 0f, Allowed + 0.001f);
                heardBlocks += peak > 0.04f ? 1 : 0;
            }
        }

        Assert.True(heardBlocks > 200, $"Only {heardBlocks} blocks were heard, too few to show anything.");
    }

    [Fact]
    public async Task TheSettingsThatAnOutputSeesWereReallySet()
    {
        // Between these two changes the voice is never both unmuted and turned up.
        var parameters = new MixerParameters(new VoiceSession(), TimeProvider.System);
        parameters.SetMuted(EngineChannel.Microphone, true);
        using var done = new CancellationTokenSource();
        var writer = Task.Run(
            () =>
            {
                for (var i = 0; i < 200_000; i++)
                {
                    parameters.SetLevel(EngineChannel.Microphone, 0f);
                    parameters.SetMuted(EngineChannel.Microphone, false);
                    parameters.SetMuted(EngineChannel.Microphone, true);
                    parameters.SetLevel(EngineChannel.Microphone, 1f);
                }

                done.Cancel();
            },
            Cancellation);

        while (!done.IsCancellationRequested)
        {
            Assert.Equal(0f, parameters.GetEffectiveGain(EngineChannel.Microphone, AudioOutputs.Others));
        }

        await writer;
    }

    [Fact]
    public async Task MeStaysClosedOnTheDeviceThatOthersHear()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync(Configuration with { Me = EndpointSelection.Device(CableInput.ToUpperInvariant()) });

        Assert.Equal((EndpointState.Blocked, EndpointProblem.SameAsOthers), (bench.StateOf(EndpointRole.Me), bench.ProblemOf(EndpointRole.Me)));
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Others));
        Assert.Single(bench.System.StreamsOf(CableInput));

        // Whichever of the two moves away, me opens.
        await bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.Device(Headphones), Cancellation);
        await bench.SettleAsync();
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Me));
        var status = await bench.Engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.Device(Headphones), Cancellation);
        Assert.Equal((EndpointState.Blocked, EndpointProblem.SameAsOthers), (status.State, status.Problem));
        status = await bench.Engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.Device(CableInput), Cancellation);
        Assert.Equal(EndpointState.Running, status.State);
    }

    [Fact]
    public async Task MeCarriesNoVoiceFromTheMomentThatOthersIsSetToItsDevice()
    {
        // Others are not to hear the microphone at all, and a slow driver keeps me from closing.
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Others, 0f);
        bench.Engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Me, 1f);
        bench.Run(50, Voice);
        var me = bench.System.Render(Headphones);
        Assert.Equal(Voice, me.Pump()[^1], 3);
        bench.HeadphonesDevice.DescribeGate.Hang();
        try
        {
            bench.Engine.RetryEndpoint(EndpointRole.Me);
            await WaitUntilAsync(() => bench.HeadphonesDevice.DescribeGate.IsBlocking, "Me was not looked at.");
            _ = bench.Engine.SelectEndpointAsync(EndpointRole.Others, EndpointSelection.Device(Headphones), Cancellation);
            me.Pump();
            for (var i = 0; i < 20; i++)
            {
                Record(bench, Microphone, Voice);
                Assert.Equal(0f, TestAudio.Peak(me.Pump()));
            }
        }
        finally
        {
            bench.HeadphonesDevice.DescribeGate.Release();
        }

        await WaitUntilAsync(() => bench.ProblemOf(EndpointRole.Me) == EndpointProblem.SameAsOthers, "Me was not closed.");
        Assert.True(me.IsDisposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMicrophoneThatIsNoLongerSelectedIsCutOffAtOnceAndComesBackWhenItIsAgain(bool external)
    {
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport, external);
        var second = bench.System.Add(new FakeEndpoint(Second, "Second microphone", "Second", AudioDeviceDirection.Capture));
        bench.Run(50, Voice);
        second.DescribeGate.Hang();
        try
        {
            // The first one is still open, because Windows does not say anything about the second.
            var select = bench.Engine.SelectEndpointAsync(EndpointRole.Microphone, EndpointSelection.Device(Second), Cancellation);
            await WaitUntilAsync(() => second.DescribeGate.IsBlocking, "The second microphone was not looked at.");
            Assert.True(bench.System.Capture(Microphone).IsRunning);
            var received = transport.Received.Count;
            bench.Tick(Secret);
            Assert.Equal(0f, TestAudio.Peak(bench.Run(20, Secret)));
            Assert.Equal(received, transport.Received.Count);
            Assert.Equal(VoiceBusState.NoMicrophone, bench.Engine.GetStatistics().VoiceBus.State);

            var session = bench.Engine.GetStatistics().VoiceBus.Session;
            var back = bench.Engine.SelectEndpointAsync(EndpointRole.Microphone, Configuration.Microphone, Cancellation);
            Assert.NotEqual(session, bench.Engine.GetStatistics().VoiceBus.Session);
            second.DescribeGate.Release();
            await Task.WhenAll(select, back);
            await bench.SettleAsync();
        }
        finally
        {
            second.DescribeGate.Release();
        }

        var heard = bench.Run(50, Voice);
        Assert.InRange(TestAudio.Peak(heard), 0f, Voice + 0.001f);
        Assert.Equal(external ? Voice * FakeVoiceTransport.Gain : Voice, heard[^1], 3);
        Assert.Equal(EndpointState.Running, bench.StateOf(EndpointRole.Microphone));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void AVoiceBusLeavesALinkAloneThatIsForAnotherMicrophone(int busEpoch, int linkEpoch)
    {
        var time = new FakeTimeProvider();
        var routing = new VoiceRouting { Source = VoiceSource.External };
        var link = new ExternalVoiceLink(routing.Session, linkEpoch, VoiceBlockFormat.FrameCount, TimeSpan.FromMilliseconds(100));
        routing.Link = link;
        var bus = new VoiceBus(
            routing, new MixerParameters(routing.Session, time), new PeakMeter(), time, busEpoch, TimeSpan.Zero, TimeSpan.Zero);
        var header = new VoiceBlockHeader(VoiceBlockFormat.Version, VoiceBlockMarks.SessionStart, (uint)routing.Session.Id, 0, AudioClock.Now(time));
        Assert.True(link.TryWriteOutput(header, new float[VoiceBlockFormat.FrameCount]));

        for (var i = 0; i < 10; i++)
        {
            var recordedFrom = AudioClock.Now(time);
            time.Advance(TimeSpan.FromMilliseconds(10));
            bus.Process(TestAudio.Constant(Block, Voice), recordedFrom, captureTimeValid: true);
        }

        Assert.False(link.TryReadInput(out _, new float[VoiceBlockFormat.FrameCount]));
        Assert.Equal(1, link.Output.Count);
    }

    [Fact]
    public async Task AVoiceChangerThatIsReplacedIsSilentAtOnceThoughItWillNotStop()
    {
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport, external: true);
        bench.Run(50, Secret);
        transport.DisconnectGate.Hang();
        try
        {
            bench.Engine.SetExternalVoiceTransport(new FakeVoiceTransport());
            bench.Tick(Secret);
            Assert.Equal(0f, TestAudio.Peak(bench.Run(20, Secret)));
        }
        finally
        {
            transport.DisconnectGate.Release();
        }
    }

    [Fact]
    public async Task AVoiceChangerThatHangsWhenAskedForItsTimingHoldsNothingUp()
    {
        var hanging = new FakeVoiceTransport();
        hanging.TimingGate.Hang();
        try
        {
            await using var bench = new EngineBench();
            await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External });
            var changes = Task.Run(
                () =>
                {
                    bench.Engine.SetExternalVoiceTransport(hanging);
                    bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
                    bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);
                },
                Cancellation);
            await changes.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            await WaitUntilAsync(() => hanging.TimingGate.IsBlocking, "It was not asked.");

            bench.Time.Advance(TimeSpan.FromSeconds(2));
            await bench.SettleAsync();
            Assert.Equal(ExternalSourceHealth.Failed, bench.Engine.GetStatistics().VoiceBus.Health);

            var next = new FakeVoiceTransport();
            bench.Engine.SetExternalVoiceTransport(next);
            await bench.SettleAsync();
            Assert.Equal((0, 1), (hanging.Connects, next.Connects));
        }
        finally
        {
            hanging.TimingGate.Release();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoFailureOfAVoiceChangerKeepsTheNextOneFromStarting(bool timing)
    {
        var failing = new FakeVoiceTransport
        {
            TimingError = timing ? new HostileException() : null,
            ConnectError = new HostileException(),
        };
        await using var bench = await StartAsync(failing, external: true);
        var bus = bench.Engine.GetStatistics().VoiceBus;
        Assert.Equal((VoiceBusState.ExternalMissing, ExternalSourceHealth.Failed), (bus.State, bus.Health));

        var next = new FakeVoiceTransport();
        bench.Engine.SetExternalVoiceTransport(next);
        await bench.SettleAsync();

        Assert.Equal(1, next.Connects);
        Assert.Equal(ExternalSourceHealth.Ready, bench.Engine.GetStatistics().VoiceBus.Health);
    }

    [Fact]
    public async Task AVoiceChangerThatDisposesWhatIsNotItsOwnDoesNotKeepTheNextOneFromStarting()
    {
        var careless = new FakeVoiceTransport();
        await using var bench = await StartAsync(careless, external: true);
        careless.Link!.InputAvailable.Dispose();

        var next = new FakeVoiceTransport();
        bench.Engine.SetExternalVoiceTransport(next);
        await bench.SettleAsync();

        Assert.Equal(1, next.Connects);
        Assert.Equal(ExternalSourceHealth.Ready, bench.Engine.GetStatistics().VoiceBus.Health);
    }

    [Fact]
    public async Task AVoiceChangerIsAskedForItsTimingOnce()
    {
        var transport = new FakeVoiceTransport();
        await using var bench = await StartAsync(transport, external: true);
        bench.MicrophoneDevice.CloseGate.Hang();
        bench.System.Capture(Microphone).Lose();
        await WaitUntilAsync(() => bench.MicrophoneDevice.CloseGate.IsBlocking, "The microphone was not closed.");
        bench.Time.Advance(TimeSpan.FromSeconds(5));
        await bench.SettleAsync();
        bench.MicrophoneDevice.CloseGate.Release();

        Assert.Equal((2, 1), (transport.Connects, transport.TimingReads));
    }

    private static void Record(EngineBench bench, string microphone, float voice)
    {
        var recordedFrom = AudioClock.Now(bench.Time);
        bench.Time.Advance(TimeSpan.FromMilliseconds(10));
        bench.System.Capture(microphone).Push(TestAudio.Constant(Block, voice), recordedFrom);
    }

    private static async Task<EngineBench> StartAsync(FakeVoiceTransport transport, bool external)
    {
        var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });
        return bench;
    }

    /// <summary>An others mixer with its queue, whose thread can be held up whenever it looks at the clock.</summary>
    private sealed class MixerRig
    {
        private readonly VoiceSession _session = new();
        private readonly OutputMixer _mixer;

        public MixerRig(int targetFrames)
        {
            Parameters = new MixerParameters(_session, Time);
            _mixer = new OutputMixer(AudioOutputs.Others, Parameters, new PeakMeter(), Time);
            _mixer.SetMicrophone(new DriftCorrector(Ring, targetFrames, OutputMixer.MaxBlockFrames, session: _session));
        }

        public InterruptedTime Time { get; } = new();

        public MixerParameters Parameters { get; }

        public AudioRingBuffer Ring { get; } = new(20000);

        /// <summary>Records frames, as the capture thread does.</summary>
        public void Speak(int frames, float voice)
        {
            if (Ring.Session != _session.Id)
            {
                Ring.MarkSession(_session.Id);
            }

            Ring.Write(TestAudio.Constant(frames, voice), AudioClock.Now(Time));
        }

        public float[] Render(int frames)
        {
            var block = new float[frames * 2];
            _mixer.Render(block);
            return block;
        }
    }

    private sealed class InterruptedTime : FakeTimeProvider
    {
        /// <summary>Gets or sets what happens, once, while the thread that asks for the time next is held up.</summary>
        public Action? Interrupt { get; set; }

        public override long GetTimestamp()
        {
            var interrupt = Interrupt;
            Interrupt = null;
            interrupt?.Invoke();
            return base.GetTimestamp();
        }
    }

    private sealed class HostileException : Exception
    {
        public override string Message => throw new InvalidOperationException("Not even a message.");
    }
}
