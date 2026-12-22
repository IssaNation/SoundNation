using SoundNation.Audio.Import;

namespace SoundNation.Audio.Tests.Import;

/// <summary>Decodes every file of the corpus and checks the sound that comes out.</summary>
public sealed class CorpusTests
{
    // MP3 and AAC add silence before and after the sound, and Windows does not always remove it.
    private const int MaxPadding = 48_000 * 16 / 100;

    private static readonly double[] AllTones = [60, 500, 700, 900, 1000, 1100, 1300, 1500];

    [Theory]
    [InlineData("vorbis-44k.ogg", "Ogg Vorbis", 44_100, 2)]
    [InlineData("vorbis-22k-mono.ogg", "Ogg Vorbis", 22_050, 1)]
    [InlineData("opus-stereo.opus", "Opus", 48_000, 2)]
    [InlineData("opus-mono.opus", "Opus", 48_000, 1)]
    [InlineData("opus-51.opus", "Opus", 48_000, 6)]
    public void OurOwnDecodersReadTheirFiles(string name, string format, int sampleRate, int channels) =>
        Check(name, format, sampleRate, channels, frames: 48_000, maxPadding: 0);

    [Theory]
    [Trait("Category", "MediaFoundation")]
    [InlineData("mp3-cbr-44k.mp3", "MP3", "MP3", 44_100, 2)]
    [InlineData("mp3-vbr-44k.mp3", "MP3", "MP3", 44_100, 2)]
    [InlineData("mp3-8k-mono.mp3", "MP3", "MP3", 8_000, 1)]
    [InlineData("mp3-cover-art.mp3", "MP3", "MP3", 44_100, 2)]
    [InlineData("aac-44k.m4a", "AAC", "M4A", 44_100, 2)]
    [InlineData("aac-22k-mono.m4a", "AAC", "M4A", 22_050, 1)]
    [InlineData("aac-48k-51.m4a", "AAC", "M4A", 48_000, 6)]
    [InlineData("aac-48k-40.m4a", "AAC", "M4A", 48_000, 4)]
    [InlineData("aac-44k.aac", "AAC", "AAC", 44_100, 2)]
    public void WindowsReadsLossyFiles(string name, string codec, string format, int sampleRate, int channels)
    {
        CorpusFiles.NeedWindowsCodec(codec);
        Check(name, format, sampleRate, channels, frames: 48_000, MaxPadding);
    }

    [Theory]
    [Trait("Category", "MediaFoundation")]
    [InlineData("alac-22k-mono.m4a", "ALAC", "M4A", 22_050, 1)]
    [InlineData("flac-16bit-22k-mono.flac", "FLAC", "FLAC", 22_050, 1)]
    [InlineData("flac-24bit-96k-mono.flac", "FLAC", "FLAC", 96_000, 1)]
    [InlineData("flac-16bit-8k-51.flac", "FLAC", "FLAC", 8_000, 6)]
    public void WindowsReadsLosslessFiles(string name, string codec, string format, int sampleRate, int channels)
    {
        CorpusFiles.NeedWindowsCodec(codec);
        Check(name, format, sampleRate, channels, frames: 24_000, maxPadding: 0);
    }

    [Theory]
    [InlineData("aiff.aiff", "AIFF")]
    [InlineData("flac-in-ogg.oga", "Convert it")]
    [InlineData("vorbis-51.ogg", "6 channels")]
    public void RefusedFilesSayWhatToDo(string name, string expectedInMessage)
    {
        var exception = Assert.Throws<SoundDecodeException>(() => CorpusFiles.Decode(CorpusFiles.ReadRefused(name), name));

        Assert.Equal(SoundDecodeFailure.UnsupportedFormat, exception.Failure);
        Assert.Contains(expectedInMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryFileOfTheCorpusIsTested()
    {
        var tested = typeof(CorpusTests).GetMethods()
            .SelectMany(method => method.GetCustomAttributes(typeof(InlineDataAttribute), inherit: false))
            .Select(data => (string)((InlineDataAttribute)data).Data[0]!);

        var files = Directory.GetFiles(CorpusFiles.Folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetFileName(file))
            .Where(file => file is not ("README.md" or "generate.sh"));

        Assert.Equal(files.Order(StringComparer.Ordinal), tested.Order(StringComparer.Ordinal));
    }

    private static void Check(string name, string format, int sampleRate, int channels, int frames, int maxPadding)
    {
        var sound = CorpusFiles.Decode(CorpusFiles.Read(name), name);
        var clip = sound.Clip;
        var analysis = sound.Analysis!;

        Assert.Empty(sound.Warnings);
        Assert.Equal((format, sampleRate, channels), (analysis.SourceFormat, analysis.SourceSampleRate, analysis.SourceChannels));
        Assert.Equal(clip.FrameCount, analysis.FrameCount);
        Assert.InRange(clip.FrameCount, frames, frames + maxPadding);

        // The tones start after a quarter of a second. Encoders smear the start a little, up to 35 ms at low rates.
        Assert.InRange(analysis.AudibleStartFrame, 12_000 - 2_000, 12_000 + 1_000 + maxPadding);

        var (left, right) = channels switch
        {
            1 => (new[] { (1000, 0.5) }, new[] { (1000, 0.5) }),
            2 => ([(1000, 0.5)], [(1500, 0.5)]),
            4 => (
                new[] { (500, 0.2), (900, 0.2 * 0.70710678), (1100, 0.2 * 0.70710678) },
                new[] { (700, 0.2), (900, 0.2 * 0.70710678), (1100, 0.2 * 0.70710678) }),
            _ => (
                new[] { (500, 0.2), (900, 0.2 * 0.70710678), (1100, 0.2 * 0.70710678) },
                new[] { (700, 0.2), (900, 0.2 * 0.70710678), (1300, 0.2 * 0.70710678) }),
        };
        CheckTones(clip.ToArray(), 0, left, (int)analysis.AudibleStartFrame);
        CheckTones(clip.ToArray(), 1, right, (int)analysis.AudibleStartFrame);
    }

    // The expected tones are there at their level, and every other one, the LFE's included, is not.
    private static void CheckTones(float[] samples, int channel, (int Frequency, double Amplitude)[] expected, int start)
    {
        // 150 ms, in which every tone completes whole periods, so that none disturbs another.
        const int Frames = 7_200;
        foreach (var frequency in AllTones)
        {
            var (level, _) = SineFit.Measure(samples, channel, frequency, start + 2_400, Frames);
            var amplitude = expected.FirstOrDefault(tone => tone.Frequency == (int)frequency).Amplitude;
            if (amplitude > 0)
            {
                Assert.Equal(20 * Math.Log10(amplitude), level, 1.0);
            }
            else
            {
                Assert.True(level < 20 * Math.Log10(expected[0].Amplitude) - 30, $"{frequency} Hz in channel {channel} at {level:F1} dBFS");
            }
        }
    }
}
