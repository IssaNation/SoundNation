using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Tests.Import;

/// <summary>Our own Ogg reader and the Opus rules around the Concentus decoder.</summary>
public sealed class OggDecodingTests
{
    // Two header pages come before the sound, and the first 312 frames are not played.
    private const int HeaderPages = 2;
    private const int PreSkip = 312;
    private const int PacketFrames = 960;

    private static readonly byte[] Opus = CorpusFiles.Read("opus-stereo.opus");

    [Fact]
    public void PagesCanBeCutDifferently() =>
        Assert.Equal(CorpusFiles.Decode(Opus).Clip.ToArray(), Decode(OggFile.OnePacketPerPage(Opus)).Clip.ToArray());

    [Fact]
    public void ALostPageBecomesSilenceOfTheSameLength()
    {
        var pages = OggFile.OnePacketPerPage(Opus);
        pages.RemoveAt(HeaderPages + 30);

        AssertPacket30IsSilent(Decode(pages));
    }

    [Fact]
    public void ADamagedPageIsLost()
    {
        var pages = OggFile.OnePacketPerPage(Opus);
        pages[HeaderPages + 30][^1] ^= 1;

        AssertPacket30IsSilent(Decode(pages));
    }

    [Fact]
    public void RubbishBetweenPagesIsSkipped()
    {
        var pages = OggFile.OnePacketPerPage(Opus);
        pages.Insert(HeaderPages + 20, [.. "OggS"u8, .. new byte[100], .. "Ogg"u8]);
        pages.Insert(HeaderPages + 10, new byte[200_000]);

        var sound = Decode(pages);

        Assert.Empty(sound.Warnings);
        Assert.Equal(CorpusFiles.Decode(Opus).Clip.ToArray(), sound.Clip.ToArray());
    }

    [Fact]
    public void ASoundWithTooMuchMissingIsDamaged()
    {
        var pages = OggFile.OnePacketPerPage(Opus);
        pages.RemoveRange(HeaderPages + 10, 8);

        Assert.Equal(SoundDecodeFailure.Damaged, Assert.Throws<SoundDecodeException>(() => Decode(pages)).Failure);
    }

    [Fact]
    public void AStreamCutOutOfALongerOneKeepsItsLength()
    {
        var sound = Decode(OggFile.OnePacketPerPage(Opus, startGranule: 1_000_000));

        Assert.Empty(sound.Warnings);
        Assert.Equal(CorpusFiles.Decode(Opus).Clip.ToArray(), sound.Clip.ToArray());
    }

    [Fact]
    public void AFileCutOffKeepsWhatIsThere()
    {
        var sound = Decode(OggFile.OnePacketPerPage(Opus)[..(HeaderPages + 25)]);

        Assert.Equal((25 * PacketFrames) - PreSkip, sound.Clip.FrameCount);
        Assert.Equal(SoundDecodeWarningKind.EndedEarly, Assert.Single(sound.Warnings).Kind);
    }

    [Fact]
    public void OnlyTheFirstOfSeveralOpusSoundsIsRead()
    {
        var sound = CorpusFiles.Decode([.. Opus, .. CorpusFiles.Read("opus-mono.opus")]);

        Assert.Equal(48_000, sound.Clip.FrameCount);
        Assert.Equal(SoundDecodeWarningKind.OnlyFirstStream, Assert.Single(sound.Warnings).Kind);
    }

    [Fact]
    public void OnlyTheFirstOfSeveralVorbisSoundsIsRead()
    {
        var second = OggFile.Pages(CorpusFiles.Read("vorbis-22k-mono.ogg"));
        foreach (var page in second)
        {
            page[14] ^= 0xFF; // Streams in one file have different numbers.
            OggFile.WithChecksum(page);
        }

        var sound = CorpusFiles.Decode([.. CorpusFiles.Read("vorbis-44k.ogg"), .. OggFile.Join(second)]);

        Assert.Equal(48_000, sound.Clip.FrameCount);
        Assert.Equal(SoundDecodeWarningKind.OnlyFirstStream, Assert.Single(sound.Warnings).Kind);
    }

    [Fact]
    public void AVorbisStreamCutOutOfALongerOneKeepsItsLength()
    {
        var pages = VorbisPages();
        foreach (var page in pages.Skip(HeaderPages))
        {
            SetPosition(page, BitConverter.ToInt64(page, 6) + 1_000_000);
        }

        Assert.Equal(CorpusFiles.Decode(CorpusFiles.Read("vorbis-44k.ogg")).Clip.ToArray(), Decode(pages).Clip.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20_000)]
    public void AVorbisEndThatIsTooLowDoesNotHang(long end)
    {
        var pages = VorbisPages();
        SetPosition(pages[^1], end);

        Assert.InRange(Decode(pages).Clip.FrameCount, 40_000, 48_000);
    }

    [Fact]
    public void AVorbisFileCutOffKeepsWhatIsThere()
    {
        var sound = Decode(VorbisPages()[..^1]);

        Assert.InRange(sound.Clip.FrameCount, 47_000, 49_000);
        Assert.Equal(SoundDecodeWarningKind.EndedEarly, Assert.Single(sound.Warnings).Kind);
    }

    [Theory]
    [InlineData(8, 16, SoundDecodeFailure.UnsupportedFormat)] // a newer version
    [InlineData(9, 3, SoundDecodeFailure.Damaged)] // 3 channels where 2 is the most
    [InlineData(18, 1, SoundDecodeFailure.Damaged)] // a channel table that is not there
    [InlineData(18, 255, SoundDecodeFailure.UnsupportedFormat)] // channels without positions
    public void OddOpusHeadersAreRefused(int at, byte value, SoundDecodeFailure failure)
    {
        var pages = OggFile.Pages(Opus);
        pages[0][OggReader.PageHeaderLength + 1 + at] = value;
        OggFile.WithChecksum(pages[0]);

        Assert.Equal(failure, Assert.Throws<SoundDecodeException>(() => Decode(pages)).Failure);
    }

    [Fact]
    public void TheOutputGainInTheHeaderIsApplied()
    {
        var pages = OggFile.Pages(Opus);
        pages[0][OggReader.PageHeaderLength + 1 + 17] = 0xFA; // -6 dB, in 1/256 dB.
        OggFile.WithChecksum(pages[0]);

        var difference = Decode(pages).Analysis!.IntegratedLufs - CorpusFiles.Decode(Opus).Analysis!.IntegratedLufs;

        Assert.Equal(-6, difference!.Value, 0.01);
    }

    [Theory]
    [InlineData(new byte[] { 0 << 3 }, 480)] // SILK, 10 ms
    [InlineData(new byte[] { 3 << 3 }, 2880)] // SILK, 60 ms
    [InlineData(new byte[] { 13 << 3 }, 960)] // hybrid, 20 ms
    [InlineData(new byte[] { 16 << 3 }, 120)] // CELT, 2.5 ms
    [InlineData(new byte[] { 31 << 3 }, 960)] // CELT, 20 ms
    [InlineData(new byte[] { (31 << 3) | 1 }, 1920)] // two frames of the same size
    [InlineData(new byte[] { (31 << 3) | 2 }, 1920)] // two frames
    [InlineData(new byte[] { (31 << 3) | 3, 6 }, 5760)] // six frames, the longest packet
    [InlineData(new byte[] { (31 << 3) | 3, 7 }, 0)] // too long
    [InlineData(new byte[] { (31 << 3) | 3 }, 0)] // the frame count is missing
    [InlineData(new byte[0], 0)]
    public void PacketLengthsAreKnownBeforeDecoding(byte[] packet, int frames) =>
        Assert.Equal(frames, OpusFileDecoder.PacketFrames(packet));

    [Fact]
    public void ThePageChecksumMatchesOtherSoftware() =>
        Assert.All(OggFile.Pages(Opus), page => Assert.Equal(BitConverter.ToUInt32(page, 22), OggReader.PageCrc(page)));

    [Fact]
    public void PacketsCanSpanPages()
    {
        // 70,000 bytes: 255 segments of 255 bytes on the first page, the rest on the second.
        var packet = new byte[70_000];
        new Random(1).NextBytes(packet);
        const int OnFirst = 255 * 255;
        var first = OggFile.WithChecksum([.. OggFile.Page([], 0, -1, flags: 2)[..26], 255, .. Enumerable.Repeat((byte)255, 255), .. packet[..OnFirst]]);
        var second = OggFile.Page(packet[OnFirst..], 1, 5, flags: 1 | 4);

        var group = new OggReader(new MemoryStream(OggFile.Join([first, second]))).ReadGroup();
        Assert.Equal(packet, Assert.Single(group!.Packets));

        // Without its beginning, the packet is gone.
        var start = OggFile.Page([1], 0, 0, flags: 2);
        BitConverter.TryWriteBytes(second.AsSpan(18), 2);
        var reader = new OggReader(new MemoryStream(OggFile.Join([start, OggFile.WithChecksum(second)])));
        reader.ReadGroup();
        Assert.Empty(reader.ReadGroup()!.Packets);
    }

    // Two pages of headers and two of sound.
    private static List<byte[]> VorbisPages() => OggFile.Pages(CorpusFiles.Read("vorbis-44k.ogg"));

    private static void SetPosition(byte[] page, long position)
    {
        BitConverter.TryWriteBytes(page.AsSpan(6), position);
        OggFile.WithChecksum(page);
    }

    private static DecodedSound Decode(IEnumerable<byte[]> pages) => CorpusFiles.Decode(OggFile.Join(pages));

    private static void AssertPacket30IsSilent(DecodedSound sound)
    {
        const int From = (30 * PacketFrames) - PreSkip;
        Assert.Equal(48_000, sound.Clip.FrameCount);
        Assert.Equal(SoundDecodeWarningKind.DamagedPartsReplaced, Assert.Single(sound.Warnings).Kind);
        Assert.Equal(0f, TestAudio.Peak(sound.Clip.ToArray().AsSpan(2 * From, 2 * PacketFrames)));
        Assert.True(TestAudio.Peak(sound.Clip.ToArray().AsSpan(2 * (From - PacketFrames), 2 * PacketFrames)) > 0.4f);
        Assert.True(TestAudio.Peak(sound.Clip.ToArray().AsSpan(2 * (From + PacketFrames), 2 * PacketFrames)) > 0.3f);
    }
}
