using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The effects remember what went through them. Nothing that was said while others must not hear it comes out of them, not even as a
/// trace: others get, sample for sample, what new effects make of the rest alone. The noise suppression here leaks on purpose.
/// </summary>
public sealed class VoiceEffectsSecrecyTests
{
    private const float Secret = 0.9f;
    private const float Allowed = 0.1f;

    /// <summary>The ways a session can run, with every effect on that the way has.</summary>
    private static readonly VoiceEffects[] Ways =
    [
        default,
        Everything with { NoiseSuppression = false },
        Everything,
    ];

    private static VoiceEffects Everything => new()
    {
        Gain = 4,
        LowCut = true,
        NoiseSuppression = true,
        NoiseSuppressionStrength = 1,
        Gate = true,
        GateThreshold = -50,
        Equalizer = true,
        Bass = 6,
        Warmth = -3,
        Mids = 2,
        Clarity = 4,
        Brightness = -2,
        Compressor = true,
        CompressorAmount = 0.7,
    };

    public static TheoryData<int, bool, Switch> WaysOfClosing()
    {
        var data = new TheoryData<int, bool, Switch>();
        foreach (var way in Enumerable.Range(0, Ways.Length))
        {
            foreach (var kind in Enum.GetValues<Switch>())
            {
                data.Add(way, false, kind);
                data.Add(way, true, kind);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(WaysOfClosing))]
    public void AfterAMuteOthersGetWhatNewEffectsMakeOfTheRestAlone(int way, bool external, Switch kind)
    {
        for (var seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            var packets = Packets(random, 45_000, largest: seed % 4 == 0 ? 480 : 2000);

            // Closed and opened up to four times in a row, anywhere: between packets, within one, or both within the same one.
            var span = seed % 3 == 0 ? 300 : 9000;
            var switches = Enumerable.Range(0, 2 * random.Next(1, 5)).Select(_ => 20_000L + random.Next(span)).Order().ToArray();
            if (seed % 5 == 0)
            {
                switches[^1] = packets.First(packet => packet.Start > switches[^1]).Start;
            }

            var rig = new VoiceBusRig(Ways[way], external);
            var next = 0;
            foreach (var packet in packets)
            {
                for (; next < switches.Length && switches[next] <= packet.DeliveredAt; next++)
                {
                    rig.AdvanceTo(switches[next]);
                    Set(rig, kind, isOpen: next % 2 == 1);
                }

                rig.AdvanceTo(packet.DeliveredAt);
                rig.Push(Speech(packet, from: switches[^1], secret: true), VoiceBusRig.TimeOf(packet.Start));
            }

            // The same packets, with silence instead of the secret, for a microphone that others hear for the first time.
            var opened = switches[^1];
            var alone = new VoiceBusRig(Ways[way], external, startFrame: opened);
            foreach (var packet in packets.Where(packet => packet.DeliveredAt >= opened))
            {
                alone.AdvanceTo(packet.DeliveredAt);
                alone.Push(Speech(packet, from: opened, secret: false), VoiceBusRig.TimeOf(packet.Start));
            }

            var heard = rig.TakeHeard();
            var expected = alone.TakeHeard();
            Assert.True(expected.Times.Length > 10_000);
            Assert.True(TestAudio.Peak(expected.Samples) > 0.05f);
            Assert.All(heard.Times, time => Assert.True(time >= VoiceBusRig.TimeOf(opened)));
            Assert.Equal(expected.Times, heard.Times);
            Assert.Equal(expected.Samples, heard.Samples);
        }
    }

    // The clock of a real driver jitters, so a packet can begin before the end of the one before it. That one was the first that others
    // may hear a part of.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void PacketsThatOverlapCarryNothingAcrossTheUnmute(int way, bool external)
    {
        const long Opened = 48_000;
        for (var late = 1; late < Block; late += 23)
        {
            var rig = new VoiceBusRig(Ways[way], external);
            Set(rig, Switch.Mute, isOpen: false);
            rig.AdvanceTo(Opened);
            Set(rig, Switch.Mute, isOpen: true);
            rig.AdvanceTo(Opened + Block);
            foreach (var start in new[] { Opened - late, Opened - (late / 2) - 1, Opened - 1 })
            {
                // All of it is secret that was recorded before the unmute, and the rest is silent.
                var packet = TestAudio.Constant(Block, Secret);
                packet.AsSpan((int)(Opened - start) * 2).Clear();
                rig.Push(packet, VoiceBusRig.TimeOf(start));
            }

            for (var frame = Opened + Block - 1; frame < Opened + 24_000; frame += Block)
            {
                rig.AdvanceTo(frame + Block);
                rig.Push(new float[Block * 2], VoiceBusRig.TimeOf(frame));
            }

            var heard = rig.TakeHeard();
            Assert.True(heard.Times.Length > 20_000);
            Assert.All(heard.Samples, sample => Assert.Equal(0f, sample));
        }
    }

    // "Only for me" in the app: the whole engine, with threads that are held up, and the switch turned at any time.
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task WhatOnlyTheUserIsToHearNeverReachesOthers(int way, bool external)
    {
        var transport = new FakeVoiceTransport(chunkBlocks: 3);
        await using var bench = new EngineBench(() => new LeakySuppressor());
        bench.Engine.SetExternalVoiceTransport(transport);
        bench.Engine.SetVoiceEffects(Ways[way]);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });

        // The effects make everything louder or softer. Silence stays silence, so with them that is all that others may get.
        var allowed = way == 0 ? Allowed : 0f;
        ChannelMix onlyMe = new(1, Muted: false, Me: 1, Others: 0);
        ChannelMix[] mixes = [onlyMe, onlyMe, new(1, false, 0, 1), new(1, false, 1, 1), new(1, true, 1, 1), onlyMe with { Level = 1.5f }];
        var mix = new ChannelMix(1, false, 0, 1);
        var random = new Random(way);
        var microphone = bench.System.Capture(Microphone);
        var (headphones, cable) = (bench.System.Render(Headphones), bench.System.Render(CableInput));
        Queue<(float[] Packet, long RecordedFrom)> waiting = [];
        int captureHeldUp = 0, renderHeldUp = 0, heardByMe = 0, heardByOthers = 0;
        for (var tick = 0; tick < 20_000; tick++)
        {
            for (var changes = random.Next(25) == 0 ? random.Next(1, 4) : 0; changes > 0; changes--)
            {
                bench.Engine.SetChannel(EngineChannel.Microphone, mix = mixes[random.Next(mixes.Length)]);
            }

            captureHeldUp = captureHeldUp > 0 ? captureHeldUp - 1 : random.Next(60) == 0 ? random.Next(60) : 0;
            renderHeldUp = renderHeldUp > 0 ? renderHeldUp - 1 : random.Next(60) == 0 ? random.Next(60) : 0;
            var others = Tick(mix.Muted || mix.Others == 0 ? Secret : allowed);
            Assert.InRange(others, 0f, allowed == 0 ? 0f : allowed + 0.001f);
        }

        Assert.True(heardByMe > 1000, $"The user heard only {heardByMe} blocks.");
        Assert.True(way > 0 || heardByOthers > 500, $"Others heard only {heardByOthers} blocks.");

        // With effects others hear something too, when they may.
        bench.Engine.SetChannel(EngineChannel.Microphone, new(1, false, 0, 1));
        (captureHeldUp, renderHeldUp, heardByOthers) = (0, 0, 0);
        for (var tick = 0; tick < 100; tick++)
        {
            Tick(Allowed);
        }

        Assert.True(heardByOthers > 50, $"Others heard only {heardByOthers} blocks.");

        // 10 ms. Returns the loudest that others got.
        float Tick(float voice)
        {
            // Five waves in each packet, so that they follow each other without a click.
            float[] packet = [.. Enumerable.Range(0, 2 * Block).Select(i => voice * MathF.Sin(MathF.Tau * (i / 2) / 96))];
            waiting.Enqueue((packet, AudioClock.Now(bench.Time)));
            bench.Time.Advance(TimeSpan.FromMilliseconds(10));
            while (captureHeldUp == 0 && waiting.TryDequeue(out var next))
            {
                microphone.Push(next.Packet, next.RecordedFrom);
                transport.Tick();
            }

            if (renderHeldUp > 0)
            {
                return 0f;
            }

            heardByMe += TestAudio.Peak(headphones.Pump()) > 0.2f ? 1 : 0;
            var others = TestAudio.Peak(cable.Pump());
            heardByOthers += others > 0.02f ? 1 : 0;
            return others;
        }
    }

    [Theory]
    [InlineData(1, 1100)]
    [InlineData(2, 1100)]
    [InlineData(1, 14_400)]
    [InlineData(2, 14_400)]
    [InlineData(1, 48_000 * 60)]
    [InlineData(2, 48_000 * 60)]
    public void NothingFromBeforeAGapComesOutWithATimeAfterIt(int way, int gap)
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            var before = Packets(random, 20_000, largest: 2000);
            var goesOn = before[^1].Start + before[^1].Frames + gap;
            var after = Packets(random, 20_000, largest: 2000).Select(packet => packet.After(goesOn)).ToArray();

            var rig = new VoiceBusRig(Ways[way]);
            var alone = new VoiceBusRig(Ways[way], startFrame: goesOn);
            foreach (var packet in before.Concat(after))
            {
                rig.AdvanceTo(packet.DeliveredAt);
                rig.Push(Speech(packet, from: goesOn, secret: true), VoiceBusRig.TimeOf(packet.Start));
            }

            foreach (var packet in after)
            {
                alone.AdvanceTo(packet.DeliveredAt);
                alone.Push(Speech(packet, from: goesOn, secret: false), VoiceBusRig.TimeOf(packet.Start));
            }

            // No session began, so what was said before is still there, with the times it was said at.
            var heard = rig.TakeHeard();
            var expected = alone.TakeHeard();
            var old = heard.Times.TakeWhile(time => time < VoiceBusRig.TimeOf(goesOn)).Count();
            Assert.True(old > 10_000 && expected.Times.Length > 10_000);
            Assert.Equal(expected.Times, heard.Times[old..]);
            Assert.Equal(expected.Samples, heard.Samples[(2 * old)..]);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void NothingFromBeforeAGapComesOutWithATimeAfterItThroughAVoiceChanger(int way)
    {
        // The last blocks from before the gap come back after the first ones that are cleaned after it, so the tone could mix them. It
        // makes everything here twice as loud, and a new one overshoots by 2 % at first. Nothing is loud enough for the limiter.
        const float Loud = 0.3f;
        const float Limit = 2 * Allowed * (1 + LeakySuppressor.Trace) * 1.03f;
        for (var seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            var before = Packets(random, 20_000, largest: 2000);
            var goesOn = before[^1].Start + before[^1].Frames + 1100;
            var effects = new VoiceEffects { Equalizer = true, Bass = 20 * Math.Log10(2), NoiseSuppression = way == 2 };
            var rig = new VoiceBusRig(effects, external: true);
            foreach (var packet in before.Concat(Packets(random, 20_000, largest: 2000).Select(packet => packet.After(goesOn))))
            {
                rig.AdvanceTo(packet.DeliveredAt);
                rig.Push(TestAudio.Constant(packet.Frames, packet.Start < goesOn ? Loud : Allowed), VoiceBusRig.TimeOf(packet.Start));
            }

            var (samples, times) = rig.TakeHeard();
            var isNew = times.Select(time => time >= VoiceBusRig.TimeOf(goesOn)).ToArray();
            Assert.InRange(isNew.Count(value => value), 10_000, 20_000);

            // The join between the two takes 2 ms at most.
            var first = Array.IndexOf(isNew, true) + 100;
            for (var frame = first; frame < times.Length; frame++)
            {
                Assert.True(!isNew[frame] || TestAudio.Left(samples, frame) < Limit);
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void NothingFromBeforeTheThreadWasHeldUpIsLeftWhenThereAreNoTimes(int way)
    {
        const int Block = 480;
        var rig = new VoiceBusRig(Ways[way]);
        var frame = 0L;
        for (; frame < 96_000; frame += Block)
        {
            Record(rig, Secret);
        }

        // Held up for half a second. The device buffer and the driver can have kept 350 ms from before that.
        frame += 24_000;
        Assert.True(TestAudio.Peak(rig.TakeHeard().Samples) > 0.3f);
        for (var i = 0; i < 35; i++)
        {
            Record(rig, Secret);
            frame += Block;
        }

        Assert.Empty(rig.TakeHeard().Times);
        var alone = new VoiceBusRig(Ways[way], startFrame: frame);
        for (var i = 0; i < 100; i++, frame += Block)
        {
            Record(rig, Allowed);
            alone.AdvanceTo(frame + Block);

            // The first of the session has a time, or the new one would drop as much as the other did.
            alone.Push(TestAudio.Constant(Block, Allowed), VoiceBusRig.TimeOf(frame));
        }

        Assert.Equal(alone.TakeHeard().Samples, rig.TakeHeard().Samples);

        void Record(VoiceBusRig bus, float voice)
        {
            bus.AdvanceTo(frame + Block);
            bus.Push(TestAudio.Constant(Block, voice), captureTime: 0, timed: false);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EveryFrameKeepsTheTimeItWasRecordedAt(int way)
    {
        VoiceEffects[] ways = [default, new() { Gain = 6 }, new() { Gain = 6, NoiseSuppression = true }];
        var gain = way == 0 ? 1f : (float)Math.Pow(10, 6 / 20.0);
        var random = new Random(2);
        var rig = new VoiceBusRig(ways[way]);
        Dictionary<float, long> recorded = [];
        var loudest = 0f;
        foreach (var packet in Packets(random, 200_000, largest: 2000).Select(packet => packet.After(1000)))
        {
            // The clock of a real driver jitters. That is no gap, and each frame keeps the time that its own packet says.
            var captureTime = VoiceBusRig.TimeOf(packet.Start) - random.Next(90_000);
            var voice = new float[packet.Frames * 2];
            for (var frame = 0; frame < packet.Frames; frame++)
            {
                // Every frame has a value of its own, and the first one is the loudest, so that the trace is the same for all.
                var value = recorded.Count == 0 ? 0.25f : 0.2f - (recorded.Count * 1e-6f);
                voice[2 * frame] = voice[(2 * frame) + 1] = value;
                loudest = Math.Max(loudest, value * gain);
                recorded.Add((value * gain) + (way == 2 ? LeakySuppressor.Trace * loudest : 0f), captureTime + AudioClock.FromFrames(frame));
            }

            rig.AdvanceTo(packet.DeliveredAt);
            rig.Push(voice, captureTime);
        }

        var (samples, times) = rig.TakeHeard();

        Assert.InRange(times.Length, recorded.Count - 1440, recorded.Count);
        Assert.Equal(recorded.Keys.Take(times.Length), Enumerable.Range(0, times.Length).Select(frame => TestAudio.Left(samples, frame)));
        Assert.Equal(recorded.Values.Take(times.Length), times);
        Assert.Equal(way == 2 ? AudioClock.TicksPerSecond / 50 : 0, rig.Ring.SessionLatency);
    }

    [Fact]
    public void AVoiceChangersAudioMayBeOlderByTheDelayOfTheEffects()
    {
        var rig = new VoiceBusRig(Everything, external: true);
        rig.AdvanceTo(2000);

        rig.Push(TestAudio.Constant(2000, Allowed), VoiceBusRig.TimeOf(0));

        Assert.Equal(TimeSpan.FromMilliseconds(120).Ticks, rig.Ring.SessionLatency);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(1, 7)]
    [InlineData(2, 7)]
    public async Task WhatOthersHearAfterAnUnmuteIsWhatNewEffectsMakeOfIt(int way, int mutedTicks)
    {
        await using var bench = new EngineBench(() => new LeakySuppressor());
        bench.Engine.SetVoiceEffects(Ways[way]);
        await bench.StartAsync();
        var random = new Random(3);
        for (var i = 0; i < 60; i++)
        {
            Record(Noise(Secret, Block));
        }

        bench.Engine.SetChannelMuted(EngineChannel.Microphone, true);
        for (var i = 0; i < mutedTicks; i++)
        {
            Record(Noise(Secret, Block));
        }

        // The unmute comes in the middle of a packet.
        var start = bench.Time.GetUtcNow();
        bench.Time.Advance(TimeSpan.FromMilliseconds(5));
        bench.Engine.SetChannelMuted(EngineChannel.Microphone, false);
        bench.Time.Advance(TimeSpan.FromMilliseconds(5));
        var spoken = Noise(Allowed, Block / 2);
        bench.System.Capture(Microphone).Push([.. Noise(Secret, Block / 2), .. spoken], start.Ticks);
        List<float> heard = [.. bench.System.Render(CableInput).Pump()];
        var alone = new VoiceBusRig(Ways[way]);
        alone.AdvanceTo(Block / 2);
        alone.Push(spoken, VoiceBusRig.TimeOf(0));
        for (var i = 0; i < 100; i++)
        {
            var packet = Noise(Allowed, Block);
            heard.AddRange(Record(packet));
            alone.AdvanceTo((Block / 2) + ((i + 1) * Block));
            alone.Push(packet, VoiceBusRig.TimeOf((Block / 2) + (i * Block)));
        }

        // The queue starts at the beginning of a block, somewhere in what was said, and fades in over 5 ms.
        var expected = alone.TakeHeard().Samples;
        var samples = heard.ToArray();
        var from = samples.AsSpan().IndexOfAnyExcept(0f) / (2 * Block) * (2 * Block);
        const int Fade = 2 * 240;
        var at = expected.AsSpan().IndexOf(samples.AsSpan(from + Fade, 200)) - Fade;
        Assert.InRange(at, 0, 2 * 2000);
        var played = samples.Length - from;
        Assert.True(played > 80 * 2 * Block);
        Assert.Equal(expected.AsSpan(at + Fade, played - Fade), samples.AsSpan(from + Fade));
        for (var i = 0; i < Fade; i++)
        {
            Assert.Equal(expected[at + i] * (i / 2) / 240, samples[from + i], 5);
        }

        float[] Record(float[] packet)
        {
            var recordedFrom = AudioClock.Now(bench.Time);
            bench.Time.Advance(TimeSpan.FromMilliseconds(10));
            bench.System.Capture(Microphone).Push(packet, recordedFrom);
            return bench.System.Render(CableInput).Pump();
        }

        float[] Noise(float level, int frames) => [.. Enumerable.Range(0, frames * 2).Select(_ => level * ((2 * random.NextSingle()) - 1))];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingSaidWhileOthersAreClosedIsEverHeardWhateverIsSwitched(bool external)
    {
        // As in VoicePermissionTests, with effects that leave what is allowed below 0.2, and what is not, or its trace, far above it or
        // at least 0.02 louder than the trace of what is allowed.
        VoiceEffects[] effects =
        [
            default,
            new() { Gate = true, GateThreshold = -60 },
            new() { Gate = true, GateThreshold = -55 },
            new() { NoiseSuppression = true, NoiseSuppressionStrength = 1 },
            new() { NoiseSuppression = true, NoiseSuppressionStrength = 0.5, Gate = true, GateThreshold = -60 },
            new() { NoiseSuppression = true, Equalizer = true, Brightness = 3 },
        ];
        var transport = new FakeVoiceTransport(chunkBlocks: 3);
        await using var bench = new EngineBench(() => new LeakySuppressor()) { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });
        var limit = (Allowed * (1 + LeakySuppressor.Trace) * (external ? FakeVoiceTransport.Gain : 1f)) + 0.001f;
        var random = new Random(1);
        var microphone = bench.System.Capture(Microphone);
        var device = bench.System.Render(CableInput);
        var isMuted = false;
        float level = 1, send = 1;
        Queue<(float[] Packet, long RecordedFrom)> waiting = [];
        int captureHeldUp = 0, renderHeldUp = 0, heardBlocks = 0;
        for (var tick = 0; tick < 30_000; tick++)
        {
            for (var changes = random.Next(25) == 0 ? random.Next(1, 4) : 0; changes > 0; changes--)
            {
                switch (random.Next(4))
                {
                    case 0:
                        bench.Engine.SetChannelMuted(EngineChannel.Microphone, isMuted = !isMuted);
                        break;
                    case 1:
                        bench.Engine.SetChannelLevel(EngineChannel.Microphone, level = 1 - level);
                        break;
                    case 2:
                        bench.Engine.SetSendLevel(EngineChannel.Microphone, AudioOutputs.Others, send = 1 - send);
                        break;
                    default:
                        bench.Engine.SetVoiceEffects(effects[random.Next(effects.Length)]);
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
                Assert.InRange(peak, 0f, limit);
                heardBlocks += peak > 0.04f ? 1 : 0;
            }
        }

        Assert.True(heardBlocks > 300, $"Only {heardBlocks} blocks were heard, too few to show anything.");
    }

    private static void Set(VoiceBusRig rig, Switch kind, bool isOpen)
    {
        switch (kind)
        {
            case Switch.Mute:
                rig.Parameters.SetMuted(EngineChannel.Microphone, !isOpen);
                break;
            case Switch.Level:
                rig.Parameters.SetLevel(EngineChannel.Microphone, isOpen ? 1f : 0f);
                break;
            default:
                rig.Parameters.SetSend(EngineChannel.Microphone, AudioOutputs.Others, isOpen ? 1f : 0f);
                break;
        }
    }

    // Every frame of what may be heard has the same value whatever came before it, and the two channels differ.
    private static float[] Speech(Packet packet, long from, bool secret)
    {
        var samples = new float[packet.Frames * 2];
        for (var i = 0; i < packet.Frames; i++)
        {
            var frame = packet.Start + i;
            var noise = (float)Math.Sin(frame * 0.05) * (float)Math.Cos(frame * 0.0131);
            samples[2 * i] = noise * (frame >= from ? Allowed * 2 : secret ? Secret : 0f);
            samples[(2 * i) + 1] = samples[2 * i] * 0.5f;
        }

        return samples;
    }

    // Packets of irregular lengths, one after the other. Some come late, so that several are waiting at once.
    private static Packet[] Packets(Random random, int frames, int largest)
    {
        List<Packet> packets = [];
        var start = 0L;
        var delivered = 0L;
        while (start < frames)
        {
            var length = largest == 480 ? 480 : random.Next(3) == 0 ? random.Next(1, 50) : random.Next(1, largest + 1);
            delivered = Math.Max(delivered, start + length + (random.Next(8) == 0 ? random.Next(3000) : 0));
            packets.Add(new Packet(start, length, delivered));
            start += length;
        }

        return [.. packets];
    }

    /// <summary>How others are closed to the voice and opened again.</summary>
    public enum Switch
    {
        /// <summary>By the mute.</summary>
        Mute,

        /// <summary>By the microphone's level.</summary>
        Level,

        /// <summary>By its send to others.</summary>
        Send,
    }

    private readonly record struct Packet(long Start, int Frames, long DeliveredAt)
    {
        public Packet After(long frame) => this with { Start = Start + frame, DeliveredAt = DeliveredAt + frame };
    }
}
