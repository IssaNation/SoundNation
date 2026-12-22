using System.Text;
using SoundNation.Audio.Import;

namespace SoundNation.Audio.Tests.Import;

public sealed class SoundFormatDetectorTests
{
    // One MPEG-1 layer III frame: 128 kbit/s, 44.1 kHz, 417 bytes.
    private static readonly byte[] Mp3Frame = [0xFF, 0xFB, 0x90, 0x00, .. new byte[413]];

    // One ADTS frame of 100 bytes, 44.1 kHz.
    private static readonly byte[] AacFrame = [0xFF, 0xF1, 0x50, 0x80, 0x0C, 0x9F, 0xFC, .. new byte[93]];

    private static readonly byte[] ThreeMp3Frames = [.. Mp3Frame, .. Mp3Frame, .. Mp3Frame];

    [Fact]
    public void MpegFramesWithoutAHeaderAreFound()
    {
        Assert.Equal(("MP3", 0), Detect(ThreeMp3Frames));
        Assert.Equal(("AAC", 0), Detect([.. AacFrame, .. AacFrame, .. AacFrame]));
        Assert.Equal(("MP3", 0), Detect(Mp3Frame));
        Assert.Equal(("MP3", 1000), Detect([.. new byte[1000], .. ThreeMp3Frames]));
    }

    [Fact]
    public void OneFrameHeaderInOtherDataIsNotASound() =>
        Assert.Equal(("unknown file", 0), Detect([1, 2, 3, .. Mp3Frame, .. new byte[1000]]));

    [Fact]
    public void TagsBeforeTheSoundAreSkipped()
    {
        byte[] tag = [.. "ID3"u8, 4, 0, 0, 0, 0, 2, 0, .. new byte[256]];

        Assert.Equal(("MP3", 266), Detect([.. tag, .. ThreeMp3Frames]));
        Assert.Equal(("MP3", 532), Detect([.. tag, .. tag, .. ThreeMp3Frames]));
        Assert.Equal(("FLAC", 266), Detect([.. tag, .. "fLaC"u8, .. new byte[50]]));
    }

    [Fact]
    public void ATagLargerThanTheProbeIsSkipped()
    {
        // A cover picture of 1 MB.
        byte[] tag = [.. "ID3"u8, 3, 0, 0, 0, 0x40, 0, 0, .. new byte[1 << 20]];

        Assert.Equal(("MP3", (1 << 20) + 10), Detect([.. tag, .. ThreeMp3Frames]));
    }

    [Theory]
    [InlineData(new byte[] { 0x7F, 0x7F, 0x7F, 0x7F })] // larger than the file
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF })] // not a valid size
    public void ATagWithAWrongSizeDoesNotHideTheSound(byte[] size) =>
        Assert.Equal(("MP3", 60), Detect([.. "ID3"u8, 4, 0, 0, .. size, .. new byte[50], .. ThreeMp3Frames]));

    [Fact]
    public void ATagWithNothingAfterItIsDamaged() =>
        AssertRefused(SoundDecodeFailure.Damaged, "MP3", [.. "ID3"u8, 4, 0, 0, 0, 0, 2, 0, .. new byte[256]]);

    [Fact]
    public void ContainersAreRecognized()
    {
        Assert.Equal("M4A", Detect([0, 0, 0, 32, .. "ftypM4A "u8, .. new byte[20]]).Name);
        Assert.Equal("M4A", Detect([0, 0, 0, 32, .. "ftypisom"u8, .. new byte[20]]).Name);
        Assert.Equal("WMA", Detect([0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, .. new byte[20]]).Name);
        Assert.Equal("WebM", Detect([0x1A, 0x45, 0xDF, 0xA3, .. new byte[20]]).Name);
    }

    [Fact]
    public void WavFilesOurReaderCannotReadGoToWindows()
    {
        var plain = WavFile.Create(tag: 1, channels: 2, bits: 16, new byte[64]);
        var adpcm = WavFile.Create(tag: 2, channels: 2, bits: 16, new byte[64]);
        byte[] rf64 = [.. "RF64"u8, .. plain[4..]];

        Assert.Equal(SoundDecoderKind.Wave, SoundFormatDetector.Detect(new MemoryStream(plain)).Decoder);
        Assert.Equal(SoundDecoderKind.MediaFoundation, SoundFormatDetector.Detect(new MemoryStream(adpcm)).Decoder);
        Assert.Equal(SoundDecoderKind.MediaFoundation, SoundFormatDetector.Detect(new MemoryStream(rf64)).Decoder);
    }

    [Fact]
    public void FilesDroppedByMistakeAreNamed()
    {
        AssertRefused(SoundDecodeFailure.NotAudio, "PNG image", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "JPEG image", [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "GIF image", [.. "GIF89a"u8, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "WebP image", [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "HEIC or AVIF image", [0, 0, 0, 24, .. "ftypheic"u8, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "ZIP archive or Office document", [0x50, 0x4B, 3, 4, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "PDF document", [.. "%PDF-1.7"u8, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "MIDI", [.. "MThd"u8, .. new byte[20]]);
        AssertRefused(SoundDecodeFailure.NotAudio, "unknown file", Encoding.UTF8.GetBytes("Just some text. ID3 OggS RIFF."));
        AssertRefused(SoundDecodeFailure.NoAudio, "empty file", []);
    }

    [Fact]
    public void RandomDataIsNotASound()
    {
        var random = new Random(1);
        var data = new byte[256 * 1024];
        for (var i = 0; i < 20; i++)
        {
            random.NextBytes(data);
            AssertRefused(SoundDecodeFailure.NotAudio, "unknown file", data);
        }
    }

    [Fact]
    public void ThePositionIsRestoredAndDoesNotMatter()
    {
        var stream = new MemoryStream(ThreeMp3Frames) { Position = 5 };

        Assert.Equal("MP3", SoundFormatDetector.Detect(stream).Name);
        Assert.Equal(5, stream.Position);
    }

    [Fact]
    public void DetectionNeverFails()
    {
        // Cut off anywhere, and with random bytes anywhere in the first part.
        var random = new Random(2);
        foreach (var path in Directory.GetFiles(CorpusFiles.Folder, "*", SearchOption.AllDirectories))
        {
            var file = File.ReadAllBytes(path);
            file = file[..Math.Min(file.Length, 2_000)];
            for (var length = 0; length < 100; length++)
            {
                SoundFormatDetector.Detect(new MemoryStream(file[..length]));
            }

            for (var i = 0; i < 200; i++)
            {
                var mutated = file.ToArray();
                for (var change = 0; change < 4; change++)
                {
                    mutated[random.Next(100)] = (byte)random.Next(256);
                }

                SoundFormatDetector.Detect(new MemoryStream(mutated));
            }
        }
    }

    private static (string Name, long Offset) Detect(byte[] file)
    {
        var format = SoundFormatDetector.Detect(new MemoryStream(file));
        return (format.Name, format.AudioOffset);
    }

    private static void AssertRefused(SoundDecodeFailure failure, string name, byte[] file)
    {
        Assert.Equal(name, Detect(file).Name);
        Assert.Equal(failure, Assert.Throws<SoundDecodeException>(() => CorpusFiles.Decode(file)).Failure);
    }
}
