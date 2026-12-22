using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Tests.Import;

public sealed class SoundConverterTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public void FortyEightKilohertzStereoIsUnchanged()
    {
        var samples = Enumerable.Range(0, 100_000).Select(i => (float)Math.Sin(i)).ToArray();

        Assert.Equal(samples, Convert(new FakeDecoder(samples) { MaxFramesPerRead = 77 }).ToArray());
    }

    [Theory]
    [InlineData(1, new[] { 1f, 1f })]
    [InlineData(2, new[] { 1f, 2f })]
    [InlineData(3, new[] { 1 + (4 * 0.70710678f), 2 + (4 * 0.70710678f) })] // FL FR FC
    [InlineData(4, new[] { 1 + (4 * 0.70710678f), 2 + (8 * 0.70710678f) })] // FL FR BL BR
    [InlineData(5, new[] { 1 + (12 * 0.70710678f), 2 + (20 * 0.70710678f) })] // FL FR FC BL BR
    [InlineData(6, new[] { 1 + (20 * 0.70710678f), 2 + (36 * 0.70710678f) })] // FL FR FC LFE BL BR
    [InlineData(7, new[] { 1 + (52 * 0.70710678f), 2 + (84 * 0.70710678f) })] // FL FR FC LFE BC SL SR
    [InlineData(8, new[] { 1 + (84 * 0.70710678f), 2 + (164 * 0.70710678f) })] // FL FR FC LFE BL BR SL SR: both pairs
    public void ChannelsAreMixedDownToStereo(int channels, float[] expected)
    {
        // Channel n holds 2^n, scaled so that the sum stays below the sample limit.
        const float Scale = 1 / 64f;
        var frame = Enumerable.Range(0, channels).Select(channel => (1 << channel) * Scale).ToArray();

        var stereo = Convert(new FakeDecoder(frame, channels)).ToArray();

        Assert.Equal(expected[0] * Scale, stereo[0], 1e-5);
        Assert.Equal(expected[1] * Scale, stereo[1], 1e-5);
    }

    [Theory]
    [InlineData(3, new[] { 0, 2 })]
    [InlineData(5, new[] { 0, 2 })]
    [InlineData(6, new[] { 0, 2 })]
    [InlineData(7, new[] { 0, 2 })]
    [InlineData(8, new[] { 0, 2 })]
    public void VorbisOrderHasTheCenterInTheMiddle(int channels, int[] front)
    {
        var layout = SpeakerLayout.Vorbis(channels);

        Assert.Equal(Speaker.FrontLeft, layout[front[0]]);
        Assert.Equal(Speaker.Center, layout[1]);
        Assert.Equal(Speaker.FrontRight, layout[front[1]]);
        Assert.Equal(channels >= 6, layout[^1] == Speaker.LowFrequency);
    }

    [Theory]
    [InlineData(44_100, 1_000, 100)]
    [InlineData(44_100, 18_000, 68)]
    [InlineData(44_100, 20_000, 50)]
    [InlineData(22_050, 10_000, 50)]
    [InlineData(96_000, 18_000, 65)]
    [InlineData(8_000, 3_500, 60)]
    public void ResamplingKeepsATonesLevelAndAddsLittleNoise(int sampleRate, double frequency, double minSnrDb)
    {
        var clip = Convert(new FakeDecoder(Tone(sampleRate, frequency, sampleRate * 2), sampleRate: sampleRate));

        var (levelDb, snrDb) = SineFit.Measure(clip.ToArray(), 0, frequency, 24_000, 48_000);

        Assert.Equal(20 * Math.Log10(0.5), levelDb, 0.1);
        Assert.True(snrDb >= minSnrDb, $"SNR {snrDb:F1} dB");
    }

    [Theory]
    [InlineData(44_100, 44_100, 48_000)]
    [InlineData(44_100, 12_345, 13_437)]
    [InlineData(22_050, 1, 3)]
    [InlineData(96_000, 9_601, 4_801)]
    [InlineData(8_000, 1_001, 6_006)]
    [InlineData(384_000, 80_000, 10_000)]
    public void ResamplingKeepsTheLength(int sampleRate, int frames, int expected) =>
        Assert.InRange(Convert(new FakeDecoder(new float[frames * 2], sampleRate: sampleRate)).FrameCount, expected - 1, expected + 1);

    [Fact]
    public void ResamplingAddsNoDelay()
    {
        var samples = new float[2 * 44_100];
        samples[2 * 22_050] = 1f;

        var clip = Convert(new FakeDecoder(samples, sampleRate: 44_100));

        Assert.Equal(24_000, Enumerable.Range(0, clip.FrameCount).MaxBy(frame => clip.ToArray()[2 * frame]));
    }

    [Fact]
    public void ALengthOverTheLimitIsRefusedBeforeDecoding()
    {
        var decoder = new FakeDecoder([]) { LengthFrames = 61 * 48_000, ErrorAtEnd = new InvalidOperationException("Read.") };

        var exception = Assert.Throws<SoundDecodeException>(() => Convert(decoder));

        Assert.Equal(SoundDecodeFailure.TooLong, exception.Failure);
        Assert.Contains("1:01 long", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASoundThatTurnsOutLongerThanTheLimitIsRefused()
    {
        var limit = TimeSpan.FromSeconds(1);

        Assert.Equal(48_000, Convert(new FakeDecoder(new float[96_000]), limit).FrameCount);
        Assert.Equal(
            SoundDecodeFailure.TooLong,
            Assert.Throws<SoundDecodeException>(() => Convert(new FakeDecoder(new float[96_002]), limit)).Failure);
    }

    [Fact]
    public void AnErrorAfterSomeSoundKeepsTheSound()
    {
        var decoder = new FakeDecoder(new float[200]) { ErrorAtEnd = new InvalidDataException() };
        var sink = new MemorySink(null);

        var warnings = SoundConverter.Convert(decoder, sink, Minute, null, CancellationToken.None);

        Assert.Equal(SoundDecodeWarningKind.EndedEarly, Assert.Single(warnings).Kind);
        Assert.Equal(200, sink.Finish().Length);
    }

    [Fact]
    public void AnErrorBeforeAnySoundIsAnError() =>
        Assert.Throws<InvalidDataException>(() => Convert(new FakeDecoder([]) { ErrorAtEnd = new InvalidDataException() }));

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void MoreThanATenthDamagedIsRefused(long damaged, bool accepted)
    {
        var decoder = new FakeDecoder(new float[2000]) { DamagedFrames = damaged };
        if (accepted)
        {
            var warnings = SoundConverter.Convert(decoder, new MemorySink(null), Minute, null, CancellationToken.None);
            Assert.Equal(SoundDecodeWarningKind.DamagedPartsReplaced, Assert.Single(warnings).Kind);
        }
        else
        {
            Assert.Equal(SoundDecodeFailure.Damaged, Assert.Throws<SoundDecodeException>(() => Convert(decoder)).Failure);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1L)]
    [InlineData(100_000L)]
    [InlineData(100_001L)]
    [InlineData(300_000L)]
    public void TheMemorySinkHoldsExactlyWhatWasWritten(long? expectedFrames)
    {
        var samples = TestAudio.Ramp(100_000);
        var sink = new MemorySink(expectedFrames);
        for (var at = 0; at < samples.Length; at += 30_000)
        {
            sink.Write(samples.AsSpan(at, Math.Min(30_000, samples.Length - at)));
        }

        Assert.Equal(samples, SoundClip.FromOwnedSamples(sink.Finish()).ToArray());
    }

    private static float[] Tone(int sampleRate, double frequency, int frames)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[2 * i] = samples[(2 * i) + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / sampleRate));
        }

        return samples;
    }

    private static SoundClip Convert(FakeDecoder decoder, TimeSpan? maxDuration = null)
    {
        var sink = new MemorySink(null);
        SoundConverter.Convert(decoder, sink, maxDuration ?? Minute, null, CancellationToken.None);
        return SoundClip.FromOwnedSamples(sink.Finish());
    }
}
