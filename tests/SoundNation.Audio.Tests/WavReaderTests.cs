using System.Buffers.Binary;

namespace SoundNation.Audio.Tests;

public sealed class WavReaderTests
{
    [Fact]
    public void Stereo16BitPcmIsReadAsFloats()
    {
        var data = new byte[8];
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0), 16384);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2), -32768);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(4), 0);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(6), 32767);

        var clip = WavReader.Read(Wav(tag: 1, channels: 2, bits: 16, data));

        Assert.Equal(2, clip.FrameCount);
        Assert.Equal([0.5f, -1f, 0f, 32767f / 32768f], clip.Samples);
    }

    [Fact]
    public void MonoIsCopiedToBothChannels()
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0), 8192);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2), -8192);

        var clip = WavReader.Read(Wav(tag: 1, channels: 1, bits: 16, data));

        Assert.Equal([0.25f, 0.25f, -0.25f, -0.25f], clip.Samples);
    }

    [Fact]
    public void TwentyFourBitPcmKeepsItsSign()
    {
        // 0x400000 is +0.5 and 0xC00000 is -0.5 in 24-bit two's complement.
        byte[] data = [0x00, 0x00, 0x40, 0x00, 0x00, 0xC0];

        var clip = WavReader.Read(Wav(tag: 1, channels: 2, bits: 24, data));

        Assert.Equal([0.5f, -0.5f], clip.Samples);
    }

    [Fact]
    public void ThirtyTwoBitFloatIsReadAndInvalidValuesBecomeSilence()
    {
        var data = new byte[8];
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(0), 0.75f);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(4), float.NaN);

        var clip = WavReader.Read(Wav(tag: 3, channels: 2, bits: 32, data));

        Assert.Equal([0.75f, 0f], clip.Samples);
    }

    [Fact]
    public void EightBitPcmIsUnsigned()
    {
        byte[] data = [128, 192];

        var clip = WavReader.Read(Wav(tag: 1, channels: 2, bits: 8, data));

        Assert.Equal([0f, 0.5f], clip.Samples);
    }

    [Fact]
    public void TheExtensibleFormatIsUnderstood()
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0), 16384);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2), 16384);

        var clip = WavReader.Read(Wav(tag: 0xFFFE, channels: 2, bits: 16, data, extensibleSubFormat: 1));

        Assert.Equal([0.5f, 0.5f], clip.Samples);
    }

    [Fact]
    public void UnknownChunksBeforeTheDataAreSkipped()
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0), 16384);

        var clip = WavReader.Read(Wav(tag: 1, channels: 2, bits: 16, data, extraChunk: true));

        Assert.Equal([0.5f, 0f], clip.Samples);
    }

    [Fact]
    public void ATruncatedFileKeepsItsWholeFrames()
    {
        var stream = Wav(tag: 1, channels: 2, bits: 16, new byte[12]);
        var bytes = stream.ToArray();

        var clip = WavReader.Read(new MemoryStream(bytes[..^5]));

        Assert.Equal(1, clip.FrameCount);
    }

    [Fact]
    public void OtherSampleRatesAreRejected()
    {
        Assert.Throws<NotSupportedException>(() => WavReader.Read(Wav(tag: 1, channels: 2, bits: 16, new byte[4], sampleRate: 44100)));
    }

    [Fact]
    public void MoreThanTwoChannelsAreRejected()
    {
        Assert.Throws<NotSupportedException>(() => WavReader.Read(Wav(tag: 1, channels: 6, bits: 16, new byte[12])));
    }

    [Fact]
    public void CompressedFormatsAreRejected()
    {
        Assert.Throws<NotSupportedException>(() => WavReader.Read(Wav(tag: 2, channels: 2, bits: 4, new byte[4])));
    }

    [Fact]
    public void ANonWavFileIsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => WavReader.Read(new MemoryStream("ID3 this is an mp3"u8.ToArray())));
    }

    [Fact]
    public void AFileWithoutDataIsInvalidData()
    {
        var bytes = Wav(tag: 1, channels: 2, bits: 16, []).ToArray();

        // Cut the data chunk header off.
        Assert.Throws<InvalidDataException>(() => WavReader.Read(new MemoryStream(bytes[..^8])));
    }

    [Fact]
    public void LoadReadsAFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"soundnation-test-{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(path, Wav(tag: 1, channels: 1, bits: 16, new byte[96]).ToArray());

            var clip = WavReader.Load(path);

            Assert.Equal(48, clip.FrameCount);
            Assert.Equal(TimeSpan.FromMilliseconds(1), clip.Duration);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static MemoryStream Wav(
        ushort tag,
        ushort channels,
        ushort bits,
        byte[] data,
        int sampleRate = 48000,
        ushort extensibleSubFormat = 0,
        bool extraChunk = false)
    {
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            var fmtLength = extensibleSubFormat != 0 ? 40 : 16;
            var blockAlign = (ushort)(channels * (bits / 8));
            writer.Write("RIFF"u8);
            writer.Write(0); // RIFF size; the reader does not need it.
            writer.Write("WAVE"u8);
            if (extraChunk)
            {
                writer.Write("LIST"u8);
                writer.Write(3);
                writer.Write(new byte[] { 1, 2, 3, 0 }); // 3 bytes plus the pad byte.
            }

            writer.Write("fmt "u8);
            writer.Write(fmtLength);
            writer.Write(tag);
            writer.Write(channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * blockAlign);
            writer.Write(blockAlign);
            writer.Write(bits);
            if (extensibleSubFormat != 0)
            {
                writer.Write((ushort)22);
                writer.Write(bits);
                writer.Write(3); // Channel mask: front left and right.
                writer.Write(extensibleSubFormat);
                writer.Write(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 });
            }

            writer.Write("data"u8);
            writer.Write(data.Length);
            writer.Write(data);
        }

        stream.Position = 0;
        return stream;
    }
}
