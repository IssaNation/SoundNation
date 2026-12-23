using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SoundNation.Audio.VoiceInput.Effects;

namespace SoundNation.Audio.Tests;

public sealed class RnNoiseTests
{
    private const int FrameLength = INoiseSuppressor.FrameLength;
    private const int DelaySamples = INoiseSuppressor.DelayFrames * FrameLength;

    /// <summary>
    /// The output, the gains and the probability of a voice against RNNoise's own code with AVX2.
    /// </summary>
    /// <remarks>
    /// They cannot be the same to the last bit. The network rounds what it hears to 127 steps, and the pitch search picks the
    /// best of candidates that are nearly equal, so the last bit of a sample sometimes tips a decision. Builds of the C code
    /// with other compiler options are as far from each other as this port is from them, and so is the port from itself when
    /// the input changes by its last bit: up to -56 dB on average, 0.8 % of the peak, 0.045 in a gain. The limits are about
    /// twice that.
    /// </remarks>
    [Theory]
    [InlineData("speech")]
    [InlineData("noise")]
    [InlineData("speech-in-noise")]
    [InlineData("silence")]
    [InlineData("clipped")]
    [InlineData("quiet")]
    public void DoesWhatTheOriginalDoes(string name)
    {
        var reference = Reference.Read(name);
        var suppressor = new RnNoise();
        var output = new float[FrameLength];
        double squares = 0, inputSquares = 0, gainDifferences = 0;
        var gainCount = 0;
        for (var frame = 0; frame < reference.FrameCount; frame++)
        {
            var input = reference.Input.AsSpan(frame * FrameLength, FrameLength);
            suppressor.Process(input, output, strength: 1);

            for (var i = 0; i < FrameLength; i++)
            {
                var difference = output[i] - reference.Output[(frame * FrameLength) + i];
                Assert.True(Math.Abs(difference) <= 0.02 * reference.InputPeak, $"Frame {frame}, sample {i}: {difference}");
                squares += difference * difference;
                inputSquares += input[i] * input[i];
            }

            var voice = reference.Voice[frame];
            Assert.Equal(voice, suppressor.VoiceProbability, 0.02f);
            if (voice == 0)
            {
                // A silent frame: the network does not run.
                Assert.Equal(0, suppressor.VoiceProbability);
                continue;
            }

            var gains = reference.Gains.AsSpan(frame * Reference.BandCount, Reference.BandCount);
            for (var band = 0; band < gains.Length; band++)
            {
                Assert.Equal(gains[band], suppressor.Gains[band], 0.1f);
                gainDifferences += Math.Abs(gains[band] - suppressor.Gains[band]);
                gainCount++;
            }
        }

        Assert.InRange(10 * Math.Log10(squares / inputSquares), double.NegativeInfinity, -50);
        Assert.InRange(gainDifferences / gainCount, 0, 0.004);
    }

    [Fact]
    public void AfterAResetItIsAsNew()
    {
        var used = new RnNoise();
        Run(used, Reference.Read("speech-in-noise").Input, strength: 0.7f);
        used.Reset();
        var input = Reference.Read("speech").Input;

        Assert.Equal(0, used.VoiceProbability);
        Assert.Equal(Run(new RnNoise(), input), Run(used, input));
    }

    [Fact]
    public void WithoutStrengthTheVoiceComesBackTwoFramesLater()
    {
        var input = Reference.Read("speech-in-noise").Input;
        var expected = HighPass(input);

        var output = Run(new RnNoise(), input, strength: 0);

        double squares = 0, inputSquares = 0;
        for (var i = 0; i < DelaySamples; i++)
        {
            Assert.InRange(output[i], -1e-6f, 1e-6f);
        }

        for (var i = DelaySamples; i < output.Length; i++)
        {
            var difference = output[i] - expected[i - DelaySamples];
            squares += difference * difference;
            inputSquares += expected[i - DelaySamples] * expected[i - DelaySamples];
        }

        Assert.InRange(10 * Math.Log10(squares / inputSquares), double.NegativeInfinity, -120);
    }

    [Fact]
    public void TheStrengthIsAFloorUnderTheGains()
    {
        var input = Reference.Read("noise").Input;

        // The last tenth of a second, where the network knows that it is noise.
        var original = Level(HighPass(input).AsSpan(^(DelaySamples + 4800)..^DelaySamples));
        var half = Level(Run(new RnNoise(), input, strength: 0.5f).AsSpan(^4800..));
        var full = Level(Run(new RnNoise(), input, strength: 1).AsSpan(^4800..));

        Assert.InRange(half / original, 0.45, 0.6);
        Assert.InRange(full / original, 0, 0.05);
    }

    [Theory]
    [InlineData(1000f)]
    [InlineData(1e30f)]
    [InlineData(float.MaxValue)]
    public void NothingIsTooLoud(float level)
    {
        var suppressor = new RnNoise();
        var input = Reference.Read("speech-in-noise").Input;

        var loud = Run(suppressor, [.. input.Select(sample => Math.Clamp(sample * level, -float.MaxValue, float.MaxValue))]);
        var after = Run(suppressor, input);

        Assert.All(loud, sample => Assert.True(float.IsFinite(sample)));
        Assert.All(after, sample => Assert.True(float.IsFinite(sample)));

        // It has forgotten the noise at the end: the voice is there again.
        Assert.InRange(Level(after.AsSpan(^9600..)) / Level(input.AsSpan(^9600..)), 0.5, 1.2);
    }

    [Fact]
    public void SilenceEndsInZerosAndNotInTinyNumbers()
    {
        var suppressor = new RnNoise();
        Run(suppressor, Reference.Read("speech").Input);

        // The high-pass alone would go on for more than a second.
        var output = Run(suppressor, new float[2 * TestAudio.Rate]);

        Assert.DoesNotContain(output, float.IsSubnormal);
        Assert.All(output[^TestAudio.Rate..], sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void ProcessingAndResettingDoNotAllocate()
    {
        var suppressor = new RnNoise();
        var input = Reference.Read("speech-in-noise").Input;
        var output = new float[input.Length];

        Assert.Equal(0, TestAudio.AllocatedBytes(() =>
        {
            suppressor.Reset();
            for (var i = 0; i < input.Length; i += FrameLength)
            {
                suppressor.Process(input.AsSpan(i, FrameLength), output.AsSpan(i, FrameLength), strength: 0.9f);
            }
        }));
    }

    [Fact]
    public void PreparingAgainCostsNothing()
    {
        RnNoise.Prepare();

        Assert.Equal(0, TestAudio.AllocatedBytes(RnNoise.Prepare));
    }

    [Fact]
    public void TheWeightsAreTheOnesTheReadmeDescribes()
    {
        using var stream = typeof(RnNoise).Assembly.GetManifestResourceStream("rnnoise-little.bin")!;

        Assert.Equal("ca51224fd4dea8e287ad3cfdd7e32e51a5fe4611d889d273a940ddce0fd956dc", Convert.ToHexStringLower(SHA256.HashData(stream)));
    }

    private static float[] Run(RnNoise suppressor, float[] input, float strength = 1)
    {
        var output = new float[input.Length];
        for (var i = 0; i < input.Length; i += FrameLength)
        {
            suppressor.Process(input.AsSpan(i, FrameLength), output.AsSpan(i, FrameLength), strength);
        }

        return output;
    }

    private static double Level(ReadOnlySpan<float> samples)
    {
        var sum = 0.0;
        foreach (var sample in samples)
        {
            sum += sample * sample;
        }

        return Math.Sqrt(sum / samples.Length);
    }

    /// <summary>The filter that RNNoise has in front.</summary>
    private static float[] HighPass(float[] input)
    {
        var output = new float[input.Length];
        float state0 = 0, state1 = 0;
        for (var i = 0; i < input.Length; i++)
        {
            // The states are rounded as in the original. It makes a difference, because the filter's poles are close to 1.
            var y = input[i] + state0;
            state0 = (float)(state1 - (2.0 * input[i]) + (1.99599f * (double)y));
            state1 = (float)(input[i] - (0.99600f * (double)y));
            output[i] = y;
        }

        return output;
    }

    /// <summary>A file in the folder RnNoise. Its README describes the format.</summary>
    private sealed class Reference
    {
        public const int BandCount = 32;

        private const int FrameBytes = (2 * sizeof(short) * FrameLength) + ((BandCount + 2) * sizeof(float));

        private Reference(int frameCount)
        {
            FrameCount = frameCount;
            Input = new float[frameCount * FrameLength];
            Output = new float[frameCount * FrameLength];
            Voice = new float[frameCount];
            Gains = new float[frameCount * BandCount];
        }

        public int FrameCount { get; }

        public float[] Input { get; }

        public float[] Output { get; }

        public float[] Voice { get; }

        public float[] Gains { get; }

        public float InputPeak => TestAudio.Peak(Input);

        public static Reference Read(string name)
        {
            ReadOnlySpan<byte> file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "RnNoise", name + ".bin"));
            var scale = BinaryPrimitives.ReadSingleLittleEndian(file) / 32768;
            file = file[sizeof(float)..];
            var reference = new Reference(file.Length / FrameBytes);
            for (var frame = 0; frame < reference.FrameCount; frame++)
            {
                var samples = MemoryMarshal.Cast<byte, short>(file[..(FrameLength * sizeof(short))]);
                var numbers = MemoryMarshal.Cast<byte, float>(file.Slice(FrameLength * sizeof(short), (BandCount + 2) * sizeof(float)));
                var results = MemoryMarshal.Cast<byte, short>(file[(FrameBytes - (FrameLength * sizeof(short)))..FrameBytes]);
                for (var i = 0; i < FrameLength; i++)
                {
                    reference.Input[(frame * FrameLength) + i] = samples[i] * scale;
                    reference.Output[(frame * FrameLength) + i] = results[i] * numbers[^1] / short.MaxValue;
                }

                reference.Voice[frame] = numbers[0];
                numbers[1..^1].CopyTo(reference.Gains.AsSpan(frame * BandCount));
                file = file[FrameBytes..];
            }

            return reference;
        }
    }
}
