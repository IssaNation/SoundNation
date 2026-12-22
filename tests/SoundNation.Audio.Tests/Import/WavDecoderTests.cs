using System.Buffers.Binary;
using SoundNation.Audio.Import;

namespace SoundNation.Audio.Tests.Import;

public sealed class WavDecoderTests
{
    [Fact]
    public void Stereo16BitPcmIsReadAsFloats()
    {
        var clip = Decode(WavFile.FromShorts([16384, -32768, 0, 32767])).Clip;

        Assert.Equal(2, clip.FrameCount);
        Assert.Equal([0.5f, -1f, 0f, 32767f / 32768f], clip.ToArray());
    }

    [Fact]
    public void MonoIsCopiedToBothChannels() =>
        Assert.Equal([0.25f, 0.25f, -0.25f, -0.25f], Decode(WavFile.FromShorts([8192, -8192], channels: 1)).Clip.ToArray());

    [Fact]
    public void TwentyFourBitPcmKeepsItsSign()
    {
        // 0x400000 is +0.5 and 0xC00000 is -0.5 in 24-bit two's complement.
        byte[] data = [0x00, 0x00, 0x40, 0x00, 0x00, 0xC0];

        Assert.Equal([0.5f, -0.5f], Decode(WavFile.Create(tag: 1, channels: 2, bits: 24, data)).Clip.ToArray());
    }

    [Fact]
    public void ThirtyTwoBitPcmIsRead()
    {
        byte[] data = [0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00, 0x80];

        Assert.Equal([0.5f, -1f], Decode(WavFile.Create(tag: 1, channels: 2, bits: 32, data)).Clip.ToArray());
    }

    [Fact]
    public void EightBitPcmIsUnsigned() =>
        Assert.Equal([0f, 0.5f], Decode(WavFile.Create(tag: 1, channels: 2, bits: 8, [128, 192])).Clip.ToArray());

    [Fact]
    public void SixtyFourBitFloatIsRead()
    {
        var data = new byte[16];
        BinaryPrimitives.WriteDoubleLittleEndian(data, 0.75);
        BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(8), -0.125);

        Assert.Equal([0.75f, -0.125f], Decode(WavFile.Create(tag: 3, channels: 2, bits: 64, data)).Clip.ToArray());
    }

    [Fact]
    public void InvalidAndAbsurdFloatsAreCorrectedWithAWarning()
    {
        var sound = Decode(WavFile.FromFloats([0.75f, float.NaN, float.PositiveInfinity, 1e38f, -100f, 2f]));

        Assert.Equal([0.75f, 0f, 0f, 16f, -16f, 2f], sound.Clip.ToArray());
        Assert.Equal(SoundDecodeWarningKind.SamplesCorrected, Assert.Single(sound.Warnings).Kind);
    }

    [Fact]
    public void TheExtensibleFormatIsUnderstood()
    {
        var file = WavFile.Create(tag: 0xFFFE, channels: 2, bits: 16, [0x00, 0x40, 0x00, 0x40], subFormat: 1);

        Assert.Equal([0.5f, 0.5f], Decode(file).Clip.ToArray());
    }

    [Fact]
    public void TheChannelMaskSaysWhereAChannelPlays()
    {
        // Left, right and LFE (0xB), where three channels without a mask would mean left, right, center.
        var file = WavFile.Create(tag: 0xFFFE, channels: 3, bits: 16, [0x00, 0x20, 0x00, 0x10, 0x00, 0x40], subFormat: 1, channelMask: 0xB);

        Assert.Equal([0.25f, 0.125f], Decode(file).Clip.ToArray());
    }

    [Fact]
    public void UnknownChunksBeforeTheDataAreSkipped() =>
        Assert.Equal([0.5f, 0f], Decode(WavFile.Create(tag: 1, channels: 2, bits: 16, [0x00, 0x40, 0, 0], extraChunk: true)).Clip.ToArray());

    [Fact]
    public void ATruncatedFileKeepsItsWholeFramesWithAWarning()
    {
        var file = WavFile.Create(tag: 1, channels: 2, bits: 16, new byte[12]);

        var sound = Decode(file[..^5]);

        Assert.Equal(1, sound.Clip.FrameCount);
        Assert.Equal(SoundDecodeWarningKind.EndedEarly, Assert.Single(sound.Warnings).Kind);
    }

    [Theory]
    [InlineData(2, 16, 345_600_000u)]
    [InlineData(1, 8, 4_000_000_000u)]
    public void ATinyFileThatDeclaresALongSoundAllocatesOnlyALittle(ushort channels, ushort bits, uint declaredLength)
    {
        var file = WavFile.Create(tag: 1, channels, bits, new byte[8], dataLength: declaredLength);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var clip = Decode(file).Clip;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(8 / (channels * bits / 8), clip.FrameCount);
        Assert.True(allocated < 2_000_000, $"Reading 8 bytes of audio allocated {allocated} bytes.");
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue)]
    public void AnUnknownDataLengthReadsToTheEnd(uint dataLength)
    {
        // 0 is a header that was never finished; 0xFFFFFFFF one written to a pipe, as ffmpeg does.
        var data = new byte[4800];
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(4798), 16384);

        var sound = Decode(WavFile.Create(tag: 1, channels: 2, bits: 16, data, dataLength: dataLength));

        Assert.Equal(1200, sound.Clip.FrameCount);
        Assert.Equal(0.5f, sound.Clip.ToArray()[^1]);
        Assert.Empty(sound.Warnings);
    }

    [Theory]
    [InlineData(7_999, 2, 16, SoundDecodeFailure.UnsupportedFormat)]
    [InlineData(384_001, 2, 16, SoundDecodeFailure.UnsupportedFormat)]
    [InlineData(-1, 2, 16, SoundDecodeFailure.UnsupportedFormat)]
    [InlineData(48_000, 9, 16, SoundDecodeFailure.UnsupportedFormat)]
    [InlineData(48_000, 0, 16, SoundDecodeFailure.UnsupportedFormat)]
    [InlineData(48_000, 2, 12, SoundDecodeFailure.UnsupportedFormat)]
    public void OddVariantsAreRefused(int sampleRate, ushort channels, ushort bits, SoundDecodeFailure failure) =>
        AssertFails(failure, WavFile.Create(tag: 1, channels, bits, new byte[144], sampleRate));

    [Fact]
    public void AFileCutOffBeforeItsDataIsDamaged()
    {
        var file = WavFile.Create(tag: 1, channels: 2, bits: 16, new byte[8]);

        AssertFails(SoundDecodeFailure.Damaged, file[..^16]); // no data chunk
        AssertFails(SoundDecodeFailure.Damaged, file[..^8]); // no data in it
        AssertFails(SoundDecodeFailure.Damaged, file[..20]); // no format
    }

    [Fact]
    public void AChunkThatClaimsFourGigabytesIsDamage()
    {
        var file = WavFile.Create(tag: 1, channels: 2, bits: 16, new byte[8], extraChunk: true);
        file.AsSpan(16, 4).Fill(0xF0); // the length of the first chunk

        AssertFails(SoundDecodeFailure.Damaged, file);
    }

    [Fact]
    public void AnEmptyDataChunkIsNoAudio() =>
        AssertFails(SoundDecodeFailure.NoAudio, WavFile.Create(tag: 1, channels: 2, bits: 16, []));

    [Fact]
    public void AnEmptyDataChunkBeforeAnotherChunkIsNoAudio()
    {
        var file = WavFile.Create(tag: 1, channels: 2, bits: 16, []);

        AssertFails(SoundDecodeFailure.NoAudio, [.. file, .. "LIST"u8, 200, 0, 0, 0, .. new byte[200]]);
        AssertFails(SoundDecodeFailure.NoAudio, [.. file, .. "id3 "u8, 0, 0, 0, 0]);
    }

    [Fact]
    public void SoundThatIsNoChunkIsReadWithoutALength()
    {
        // ASCII, but what follows is no length that fits in the file.
        byte[] data = [.. "LIST"u8, 0, 0, 0, 64, .. new byte[40]];

        Assert.Equal(12, Decode(WavFile.Create(tag: 1, channels: 2, bits: 16, data, dataLength: 0)).Clip.FrameCount);
    }

    private static DecodedSound Decode(byte[] file) => new SoundFileDecoder().Decode(new MemoryStream(file), "sound.wav");

    private static void AssertFails(SoundDecodeFailure failure, byte[] file) =>
        Assert.Equal(failure, Assert.Throws<SoundDecodeException>(() => Decode(file)).Failure);
}
