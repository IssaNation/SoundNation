using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Core.Voice;

namespace SoundNation.Audio.Tests;

/// <summary>
/// What each effect on the voice does, in numbers.
/// </summary>
public sealed class VoiceChainTests
{
    private const int Block = VoiceChain.BlockFrames;
    private const int Millisecond = TestAudio.Rate / 1000;

    [Theory]
    [InlineData(20, -24.1)]
    [InlineData(40, -12.3)]
    [InlineData(80, -3)]
    [InlineData(160, -0.3)]
    [InlineData(1000, 0)]
    public void TheLowCutTakesOutRumbleAndLeavesTheVoice(double frequency, double decibels) =>
        Assert.Equal(decibels, ResponseTo(frequency, new() { LowCut = true }), 0.1);

    [Theory]
    [InlineData(20, 6, 0, 0, 0, 0, 6)]
    [InlineData(120, 6, 0, 0, 0, 0, 3)]
    [InlineData(2000, 6, 0, 0, 0, 0, 0)]
    [InlineData(250, 0, -9, 0, 0, 0, -9)]
    [InlineData(5000, 0, -9, 0, 0, 0, 0)]
    [InlineData(1000, 0, 0, 12, 0, 0, 12)]
    [InlineData(50, 0, 0, 12, 0, 0, 0)]
    [InlineData(3500, 0, 0, 0, 4, 0, 4)]
    [InlineData(100, 0, 0, 0, 4, 0, 0)]
    [InlineData(20000, 0, 0, 0, 0, -12, -12)]
    [InlineData(8000, 0, 0, 0, 0, -12, -6)]
    [InlineData(500, 0, 0, 0, 0, -12, 0)]
    public void EachBandOfTheToneIsWhereItShouldBe(
        double frequency, double bass, double warmth, double mids, double clarity, double brightness, double decibels)
    {
        var effects = new VoiceEffects { Equalizer = true, Bass = bass, Warmth = warmth, Mids = mids, Clarity = clarity, Brightness = brightness };

        Assert.Equal(decibels, ResponseTo(frequency, effects), 0.15);
    }

    [Theory]
    [InlineData(-12)]
    [InlineData(9)]
    [InlineData(30)]
    public void TheGainIsInDecibels(double gain) => Assert.Equal(gain, ResponseTo(1000, new() { Gain = gain }), 0.01);

    [Theory]
    [InlineData(1, -60, 8)]
    [InlineData(1, -29, 8)]
    [InlineData(1, -26, 7.44)]
    [InlineData(1, -23, 5.75)]
    [InlineData(1, -18, 2)]
    [InlineData(1, -6, -7)]
    [InlineData(0.5, -60, 3.4)]
    [InlineData(0.5, -18, 1)]
    [InlineData(0.5, -12, -2.6)]
    public void TheCompressorFollowsItsCurve(double amount, double level, double decibels) =>
        Assert.Equal(decibels, ResponseTo(1000, new() { Compressor = true, CompressorAmount = amount }, level), 0.15);

    [Fact]
    public void SpeechAtAnOrdinaryLevelGetsAtMostTwoDecibelsLouder()
    {
        for (var amount = 0.1; amount <= 1; amount += 0.1)
        {
            Assert.InRange(ResponseTo(1000, new() { Compressor = true, CompressorAmount = amount }, level: -18), 0, 2.1);
        }
    }

    [Fact]
    public void TheCompressorTakesItsTimes()
    {
        // From below the knee to 6 dB above the threshold: 4.5 dB less, of which the attack does 63 % in 10 ms.
        float[] input = [.. Tone(1000, -40, 48000), .. Tone(1000, -20, 48000), .. Tone(1000, -40, 48000)];
        var output = Run(new VoiceEffects { Compressor = true, CompressorAmount = 1 }, input);

        Assert.InRange(Reduction(48000 + (5 * Millisecond)), 0.5, 2.6);
        Assert.InRange(Reduction(48000 + (15 * Millisecond)), 2.6, 4.1);
        Assert.InRange(Reduction(48000 + (100 * Millisecond)), 4.4, 4.6);
        Assert.InRange(Reduction(96000 + (120 * Millisecond)), 1.4, 2.2);
        Assert.InRange(Reduction(96000 + (900 * Millisecond)), 0, 0.1);

        // How much louder a quiet tone would be than this one, over one of its periods.
        double Reduction(int at) => 8 - Decibels(Rms(output.AsSpan(at, 48)) / Rms(input.AsSpan(at, 48)));
    }

    [Fact]
    public void TheGateOpensFastHoldsAndClosesSlowly()
    {
        const int Silence = 100 * Millisecond;
        const int Speech = 300 * Millisecond;
        var input = Constant(-60, Silence).Concat(Constant(-20, Speech)).Concat(Constant(-60, 48000)).ToArray();

        var output = Run(new VoiceEffects { Gate = true, GateThreshold = -40 }, input);

        Assert.All(output[..Silence], sample => Assert.Equal(0f, sample));
        Assert.InRange(GainAt(Silence + Millisecond), 0.3f, 0.7f);
        Assert.Equal(1f, GainAt(Silence + (3 * Millisecond)), 5);

        // The level takes 30 ms to fall to 46 dB below full scale; from there it holds for 180 ms and closes in 120 ms.
        const int Falls = Silence + Speech + (30 * Millisecond);
        Assert.Equal(1f, GainAt(Falls + (178 * Millisecond)), 5);
        Assert.InRange(GainAt(Falls + (240 * Millisecond)), 0.45f, 0.55f);
        Assert.InRange(GainAt(Falls + (298 * Millisecond)), 0.001f, 0.05f);
        Assert.All(output[(Falls + (302 * Millisecond))..], sample => Assert.Equal(0f, sample));

        float GainAt(int at) => output[at] / input[at];
    }

    [Theory]
    [InlineData(-39, -45, true)]
    [InlineData(-41, -45, false)]
    [InlineData(-39, -47, false)]
    public void TheGateStaysOpenDownToSixDecibelsBelowWhatOpensIt(double first, double then, bool isOpen)
    {
        var output = Run(new VoiceEffects { Gate = true, GateThreshold = -40 }, [.. Constant(first, 48000), .. Constant(then, 48000)]);

        Assert.Equal(isOpen ? Math.Pow(10, then / 20) : 0, output[^1], 0.00001);
    }

    // A noise between the two levels would otherwise never close a gate that was off or lower before, whatever the user sets.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AGateThatIsTurnedOnOrUpClosesForWhatDoesNotOpenIt(bool wasOn, bool suppressed)
    {
        var before = new VoiceEffects { Gate = wasOn, GateThreshold = -50, NoiseSuppression = suppressed, Gain = 0.1 };
        var after = new VoiceChainValues(before with { Gate = true, GateThreshold = -40 });

        Assert.All(HeardAfter(-43)[^48000..], sample => Assert.Equal(0f, sample));

        // The voice goes on as if nothing had happened.
        var voice = HeardAfter(-30);
        Assert.All(voice, sample => Assert.Equal(voice[0], sample));

        float[] HeardAfter(double level)
        {
            var chain = Start(before, new());
            Run(chain, Constant(level, 48000));
            return Run(chain, Constant(level, 2 * 48000), before: _ => chain.Use(after));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMeterShowsWhatTheGateLooksAt(bool gate)
    {
        var meter = new PeakMeter();
        var chain = Start(new VoiceEffects { Gain = 6, Gate = gate, GateThreshold = -10 }, meter);

        Run(chain, Tone(1000, -30, 48000));

        // After the gain, also while the gate is closed or off.
        Assert.Equal(-24, Decibels(meter.Peak), 0.2);
        chain.Begin(new VoiceChainValues(default));
        Assert.Equal(0f, meter.Peak);
    }

    [Theory]
    [InlineData(0.35, 0)]
    [InlineData(1, 0)]
    [InlineData(1, 0.2)]
    [InlineData(0, 1)]
    public void AnotherAmountOfCompressionNeitherDipsNorJumps(double before, double after)
    {
        var chain = Start(Compressed(before), new());
        var input = Constant(-8, 48000);
        var from = Run(chain, input)[^1];

        var output = Run(chain, input, before: _ => chain.Use(new VoiceChainValues(Compressed(after))));

        // Between the two levels all the way, but for half a decibel.
        Assert.True(Math.Abs(Decibels(output[^1] / from)) > 1);
        Assert.All(output, sample => Assert.InRange(sample, Math.Min(from, output[^1]) * 0.944f, Math.Max(from, output[^1]) * 1.06f));

        // The other effect keeps the voice on the same way when there is no compression.
        static VoiceEffects Compressed(double amount) => new() { Gain = 0.1, Compressor = true, CompressorAmount = amount };
    }

    [Fact]
    public void NothingIsLouderThanTheLimiterAllows()
    {
        var output = Run(new VoiceEffects { Gain = 30 }, Tone(220, -6, 48000));

        Assert.Equal(-3, Decibels(VoiceChain.Ceiling), 0.001);
        Assert.InRange(TestAudio.Peak(output), VoiceChain.Ceiling * 0.99f, VoiceChain.Ceiling);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChangeOfValuesDoesNotClick(bool suppressed)
    {
        VoiceEffects[] sets =
        [
            new() { Gain = 1 },
            new() { Gain = 12, LowCut = true },
            new() { Equalizer = true, Bass = 12, Warmth = 12, Mids = -12, Clarity = 12, Brightness = 12 },
            new() { Equalizer = true, Bass = -12, Warmth = -12, Mids = 12, Brightness = -12, Compressor = true, CompressorAmount = 1 },
            new() { Gate = true, GateThreshold = -10 },
            new() { Gain = -12, Gate = true, GateThreshold = -80, Compressor = true, CompressorAmount = 0.3 },
        ];
        var values = sets.Select(set => new VoiceChainValues(set with { NoiseSuppression = suppressed })).ToArray();

        // Not a whole number of periods in a block, so that changes come anywhere in the wave.
        var input = Tone(190, -30, 480 * 1000);

        // Some of the sets are louder together than each alone. A jump in one of the gains would still be many times larger.
        var loudest = sets[2] with { Gain = 12, NoiseSuppression = suppressed };
        var steady = LargestStep(Run(loudest, input));
        var random = new Random(1);

        var chain = Start(values[0].Effects, new());
        var output = Run(chain, input, before: _ => chain.Use(values[random.Next(values.Length)]));

        Assert.InRange(LargestStep(output), 0.1f * steady, 1.2f * steady);

        // From where the voice has come up.
        static float LargestStep(float[] samples) => samples.Skip(Block).Zip(samples.Skip(Block + 1), (a, b) => Math.Abs(b - a)).Max();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsNotANumberIsSilentAndGoneRightAfter(bool suppressed)
    {
        var effects = Everything(suppressed);
        float[] bad = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, float.MinValue];
        var chain = Start(effects, new());
        var voice = Tone(300, -20, 48000);
        Run(chain, voice);

        var during = Run(chain, [.. Enumerable.Range(0, 10 * Block).Select(i => bad[i % bad.Length])]);
        var after = Run(chain, voice);

        Assert.All(during.Concat(after), sample => Assert.True(Math.Abs(sample) <= VoiceChain.Ceiling));

        // The limiter and the compressor may still hold back what comes right after something that loud.
        Assert.True(Rms(after.AsSpan(5 * Block, Block)) > 0.003);
        Assert.Equal(Rms(Run(effects, voice).AsSpan(^4800..)), Rms(after.AsSpan(^4800..)), 0.001);
    }

    [Fact]
    public void AVoiceChangersNonsenseDoesNotStayInTheTone()
    {
        var chain = Start(Everything(suppressed: false), new());
        chain.Shape(Enumerable.Repeat(float.NaN, Block).ToArray());
        var block = Tone(300, -20, Block);

        chain.Shape(block);

        Assert.All(block, sample => Assert.True(float.IsFinite(sample)));
        Assert.True(Rms(block) > 0.01);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterALongSilenceNothingIsLeft(bool suppressed)
    {
        var effects = Everything(suppressed) with { Gate = false };
        var voice = Tone(300, -40, 48000);
        var chain = Start(effects, new());

        // Without the trace that the other one leaves on purpose.
        Run(chain, voice);
        var silence = Run(chain, new float[8 * 48000]);
        var after = Run(chain, voice);

        Assert.All(silence, sample => Assert.False(float.IsSubnormal(sample)));
        Assert.All(silence[48000..], sample => Assert.Equal(0f, sample));

        // The first frames are the end of the silence. The filters, levels and gains are those of a new chain, to the bit.
        var delay = suppressed ? 2 * Block : 0;
        Assert.Equal(Run(effects, voice), after[delay..]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.25, -10.2)]
    [InlineData(0.5, -20.8)]
    [InlineData(0.8, -36.3)]
    [InlineData(1, double.NegativeInfinity)]
    public void TheStrengthOfNoiseSuppressionFollowsTheEar(double strength, double decibelsLeft)
    {
        var suppressor = new LeakySuppressor();
        var chain = new VoiceChain(suppressor, new PeakMeter());
        chain.Begin(new VoiceChainValues(new() { NoiseSuppression = true, NoiseSuppressionStrength = 0.4 }));

        chain.Use(new VoiceChainValues(new() { NoiseSuppression = true, NoiseSuppressionStrength = strength }));
        Run(chain, new float[Block]);

        Assert.Equal(decibelsLeft, 20 * Math.Log10(1 - suppressor.Strength), 0.1);
    }

    [Fact]
    public void ValuesThatNeedAnotherWayWaitForTheirSession()
    {
        var chain = Start(new VoiceEffects { Gain = 6 }, new());

        chain.Use(new VoiceChainValues(new() { Gain = 12, NoiseSuppression = true }));
        Assert.Equal((VoiceWay.Direct, 0L), (chain.Way, chain.Delay));
        Assert.Equal(6, Decibels(Run(chain, Constant(-40, Block))[^1] / Constant(-40, 1)[0]), 0.01);

        chain.Begin(new VoiceChainValues(new() { Gain = 12, NoiseSuppression = true }));
        Assert.Equal((VoiceWay.Suppressed, AudioClock.TicksPerSecond / 50), (chain.Way, chain.Delay));
    }

    [Fact]
    public void ItAllocatesNothingAlsoWhenValuesChange()
    {
        var chain = Start(Everything(suppressed: true), new());
        VoiceChainValues[] values =
        [
            new(Everything(suppressed: true)),
            new(new() { NoiseSuppression = true, Gain = 5 }),
            new(Everything(suppressed: false)),
            new(new() { Gain = 5 }),
            new(default),
        ];
        var packet = TestAudio.Constant(700, 0.3f);

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                chain.Use(values[i % 2]);
                chain.Use(values[2 + (i % 2)]);
                for (var at = 0; at < 700;)
                {
                    at += chain.Clean(packet, at, captureTime: 0);
                    chain.Shape(chain.Voice);
                }

                if (i % 50 == 0)
                {
                    chain.Begin(values[i / 50 % values.Length]);
                }
            }
        });

        Assert.Equal(0, allocated);
    }

    private static VoiceEffects Everything(bool suppressed) => new()
    {
        Gain = 3,
        LowCut = true,
        NoiseSuppression = suppressed,
        NoiseSuppressionStrength = 1,
        Gate = true,
        GateThreshold = -50,
        Equalizer = true,
        Bass = 3,
        Warmth = -3,
        Mids = 1,
        Clarity = 3,
        Brightness = 2,
        Compressor = true,
        CompressorAmount = 0.5,
    };

    private static VoiceChain Start(VoiceEffects effects, PeakMeter gateMeter)
    {
        var chain = new VoiceChain(new RnNoiseStandIn(), gateMeter);
        chain.Begin(new VoiceChainValues(effects));
        return chain;
    }

    private static float[] Run(VoiceEffects effects, float[] mono) => Run(Start(effects, new()), mono);

    private static float[] Run(VoiceChain chain, float[] mono, Action<int>? before = null)
    {
        var stereo = new float[mono.Length * 2];
        for (var i = 0; i < mono.Length; i++)
        {
            stereo[2 * i] = stereo[(2 * i) + 1] = mono[i];
        }

        List<float> output = [];
        for (var at = 0; at < mono.Length;)
        {
            before?.Invoke(at);
            at += chain.Clean(stereo, at, captureTime: 0);
            chain.Shape(chain.Voice);
            output.AddRange(chain.Voice);
        }

        return [.. output];
    }

    // How much louder a tone comes out, once everything has settled.
    private static double ResponseTo(double frequency, VoiceEffects effects, double level = -40)
    {
        var input = Tone(frequency, level, 2 * 48000);
        return Decibels(Rms(Run(effects, input).AsSpan(48000)) / Rms(input.AsSpan(48000)));
    }

    // The level is the root mean square, as the gate and the compressor see it.
    private static float[] Tone(double frequency, double level, int frames)
    {
        var amplitude = Math.Pow(10, level / 20) * Math.Sqrt(2);
        return [.. Enumerable.Range(0, frames).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * frequency * i / TestAudio.Rate)))];
    }

    private static float[] Constant(double level, int frames) => [.. Enumerable.Repeat((float)Math.Pow(10, level / 20), frames)];

    private static double Rms(ReadOnlySpan<float> samples)
    {
        var sum = 0.0;
        foreach (var sample in samples)
        {
            sum += (double)sample * sample;
        }

        return Math.Sqrt(sum / samples.Length);
    }

    private static double Decibels(double ratio) => 20 * Math.Log10(ratio);

    /// <summary>Only the delay of noise suppression, so that these tests do not depend on what the network does.</summary>
    private sealed class RnNoiseStandIn : INoiseSuppressor
    {
        private readonly float[] _delayed = new float[INoiseSuppressor.FrameLength * INoiseSuppressor.DelayFrames];

        public void Reset() => Array.Clear(_delayed);

        public void Process(ReadOnlySpan<float> input, Span<float> output, float strength)
        {
            _delayed.AsSpan(0, Block).CopyTo(output);
            _delayed.AsSpan(Block).CopyTo(_delayed);
            input.CopyTo(_delayed.AsSpan(Block));
        }
    }
}
