using SoundNation.Audio.Tests.Fakes;
using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Core.Voice;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The effects on the voice as a part of the engine: setting them, when they interrupt the voice, and what is measured.
/// </summary>
public sealed class VoiceEffectsTests
{
    private const float Spoken = 0.1f;

    // Twice as loud, to the ear of these tests.
    private static readonly VoiceEffects Louder = new() { Gain = 20 * Math.Log10(2) };

    [Fact]
    public async Task ValuesOutOfRangeAreRejectedAndChangeNothing()
    {
        await using var bench = new EngineBench();
        await bench.StartAsync();
        bench.Engine.SetVoiceEffects(Louder);
        double[] never = [double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        VoiceEffects[] wrong =
        [
            .. never.Concat([-12.1, 30.1]).Select(value => new VoiceEffects { Gain = value }),
            .. never.Concat([-0.1, 1.1]).Select(value => new VoiceEffects { NoiseSuppressionStrength = value }),
            .. never.Concat([-80.1, -9.9, 0]).Select(value => new VoiceEffects { Gate = true, GateThreshold = value }),
            .. never.Concat([-12.1, 12.1]).SelectMany(value => new VoiceEffects[]
            {
                new() { Bass = value },
                new() { Warmth = value },
                new() { Mids = value },
                new() { Clarity = value },
                new() { Brightness = value },
            }),
            .. never.Concat([-0.1, 1.1]).Select(value => new VoiceEffects { CompressorAmount = value }),
        ];

        Assert.All(wrong, effects => Assert.Throws<ArgumentOutOfRangeException>(() => bench.Engine.SetVoiceEffects(effects)));

        Assert.Equal(2 * Spoken, bench.Run(50, Spoken)[^1], 3);
    }

    [Fact]
    public async Task EveryPresetAndTheDefaultAreAccepted()
    {
        await using var engine = new AudioEngine();

        Assert.All(VoicePresets.All, preset => engine.SetVoiceEffects(preset.Effects));
        engine.SetVoiceEffects(default);
    }

    [Fact]
    public async Task TheyBelongToTheEngineAndNotToARunOrADevice()
    {
        await using var bench = new EngineBench();
        bench.Engine.SetVoiceEffects(Louder);

        await bench.StartAsync();
        Assert.Equal(2 * Spoken, bench.Run(50, Spoken)[^1], 3);

        bench.System.Capture(Microphone).Lose();
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, bench.System.StreamsOf(Microphone).Count);
        Assert.Equal(2 * Spoken, bench.Run(50, Spoken)[^1], 3);

        await bench.Engine.StopAsync(TestContext.Current.CancellationToken);
        await bench.StartAsync();
        Assert.Equal(2 * Spoken, bench.Run(50, Spoken)[^1], 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyAnotherWayInterruptsTheVoice(bool external)
    {
        var transport = new FakeVoiceTransport();
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        await bench.StartAsync(Configuration with { VoiceSource = external ? VoiceSource.External : VoiceSource.Microphone });

        // Off, a value, another value, the same again, with noise suppression, another value, and off.
        VoiceEffects[] steps =
        [
            new() { Equalizer = true, Mids = 0 },
            Louder,
            new() { Gate = true, GateThreshold = -60 },
            new() { Gate = true, GateThreshold = -60 },
            new() { NoiseSuppression = true },
            new() { NoiseSuppression = true, NoiseSuppressionStrength = 1, LowCut = true },
            default,
        ];
        bool[] interrupts = [false, true, false, false, true, false, true];
        for (var i = 0; i < steps.Length; i++)
        {
            bench.Run(50, Spoken);
            var session = bench.Engine.GetStatistics().VoiceBus.Session;

            bench.Engine.SetVoiceEffects(steps[i]);

            Assert.Equal(interrupts[i], session != bench.Engine.GetStatistics().VoiceBus.Session);
            var heard = bench.Run(20, Spoken);
            Assert.Equal(interrupts[i], heard.Contains(0f));

            // A voice changer has two more blocks of its own.
            Assert.NotEqual(0f, heard[^1]);
        }

        Assert.Equal(0, bench.Engine.GlitchCount);
    }

    [Fact]
    public void WithoutEffectsTheVoiceIsUntouchedInStereo()
    {
        // The equalizer is on, but with nothing to do.
        var rig = new VoiceBusRig(new() { Equalizer = true, NoiseSuppressionStrength = 1 });
        var random = new Random(1);
        float[] packet = [.. Enumerable.Range(0, 2 * 700).Select(_ => 2 * random.NextSingle()), float.NaN, 100f];
        rig.AdvanceTo(701);

        rig.Push(packet, VoiceBusRig.TimeOf(0));

        Assert.Equal(packet.Select(BitConverter.SingleToInt32Bits), rig.TakeHeard().Samples.Select(BitConverter.SingleToInt32Bits));
    }

    [Theory]
    [InlineData(VoiceSource.Microphone, 1f)]
    [InlineData(VoiceSource.External, FakeVoiceTransport.Gain)]
    public async Task AVoiceChangerGetsTheVoiceCleanedAndWhatItMakesOfItIsShaped(VoiceSource source, float gain)
    {
        // Cleaned: the gain. Shaped: the limiter.
        var transport = new FakeVoiceTransport();
        float[] submitted = [];
        transport.Alter = (header, samples) =>
        {
            submitted = samples;
            return header;
        };
        await using var bench = new EngineBench { AfterMicrophone = transport.Tick };
        bench.Engine.SetExternalVoiceTransport(transport);
        bench.Engine.SetVoiceEffects(new() { Gain = 20 });
        await bench.StartAsync(Configuration with { VoiceSource = source });

        Assert.Equal(Spoken * gain * 0.5f * 10, bench.Run(50, Spoken / 2)[^1], 3);
        Assert.Equal(VoiceChain.Ceiling, bench.Run(50, Spoken * 3)[^1], 3);
        if (source == VoiceSource.External)
        {
            Assert.Equal(Spoken * 3 * 10 * gain, submitted[^1], 3);
        }
    }

    [Fact]
    public async Task TheGatesMeterIsClearedLikeTheVoices()
    {
        await using var bench = new EngineBench();
        bench.Engine.SetVoiceEffects(Louder);
        await bench.StartAsync();
        var meter = bench.Engine.Meters.Gate;
        bench.Run(50, Spoken);
        Assert.Equal(2 * Spoken, meter.Peak, 3);

        // Without effects nothing measures it.
        bench.Engine.SetVoiceEffects(default);
        bench.Tick(Spoken);
        Assert.Equal(0f, meter.Peak);
        bench.Engine.SetVoiceEffects(Louder);
        bench.Run(50, Spoken);

        bench.System.Capture(Microphone).Lose();
        await bench.SettleAsync();
        Assert.Equal(0f, meter.Peak);
        await bench.AdvanceAsync(TimeSpan.FromSeconds(1));
        bench.Run(50, Spoken);
        Assert.Equal(2 * Spoken, meter.Peak, 3);

        await bench.Engine.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0f, meter.Peak);
    }

    [Fact]
    public async Task TheLongestTimeForAPacketIsMeasured()
    {
        var suppressor = new CostlySuppressor();
        await using var bench = new EngineBench(() => suppressor);
        await bench.StartAsync();
        bench.Run(20, Spoken);
        Assert.Equal(double.NaN, bench.Engine.GetStatistics().Microphone.MaxEffectsMilliseconds);

        bench.Engine.SetVoiceEffects(new() { NoiseSuppression = true });
        bench.Tick(Spoken);
        suppressor.Work = () => bench.Time.Advance(TimeSpan.FromMilliseconds(3));
        bench.Tick(Spoken);
        suppressor.Work = () => bench.Time.Advance(TimeSpan.FromMilliseconds(1));
        bench.Tick(Spoken);
        Assert.Equal(3, bench.Engine.GetStatistics().Microphone.MaxEffectsMilliseconds, 3);

        bench.Engine.ResetMinMaxStatistics();
        bench.Tick(Spoken);
        Assert.Equal(1, bench.Engine.GetStatistics().Microphone.MaxEffectsMilliseconds, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAllocationCounterCoversTheEffects(bool allocates)
    {
        var suppressor = new CostlySuppressor();
        await using var bench = new EngineBench(() => suppressor);
        bench.Engine.SetVoiceEffects(VoicePresets.Clear.Effects);
        await bench.StartAsync();
        bench.Run(20, Spoken);

        object? kept = null;
        suppressor.Work = allocates ? () => kept = new byte[1000] : null;

        // Now and then some bytes are charged that nobody here allocated: see TestAudio.AllocatedBytes. So the least of a few runs counts.
        var least = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var before = bench.Engine.GetStatistics().Microphone.AudioThreadAllocatedBytes;
            bench.Run(20, Spoken);
            least = Math.Min(least, bench.Engine.GetStatistics().Microphone.AudioThreadAllocatedBytes - before);
        }

        Assert.InRange(least, allocates ? 20_000 : 0, allocates ? 30_000 : 1000);
        Assert.Equal(allocates, kept is not null);
    }

    private sealed class CostlySuppressor : INoiseSuppressor
    {
        /// <summary>Gets or sets what else happens for each frame.</summary>
        public Action? Work { get; set; }

        public void Reset()
        {
        }

        public void Process(ReadOnlySpan<float> input, Span<float> output, float strength)
        {
            Work?.Invoke();
            input.CopyTo(output);
        }
    }
}
