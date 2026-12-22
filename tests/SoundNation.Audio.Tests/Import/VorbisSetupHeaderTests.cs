using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Tests.Import;

/// <summary>
/// Setup headers made to exhaust NVorbis. Without the check, none of them takes more than 1 GB, and those
/// that never end stop with the test process.
/// </summary>
public sealed class VorbisSetupHeaderTests
{
    private const long MaxAllocated = 32L << 20;

    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);

    [Fact]
    public void AHeaderWithEveryPartDecodes()
    {
        var sound = CorpusFiles.Decode(VorbisFile(bits => WriteSetup(bits, WriteSmallBook)));

        Assert.True(sound.Clip.FrameCount > 0);
        Assert.Equal(0f, TestAudio.Peak(sound.Clip.ToArray()));
    }

    [Theory]
    [InlineData("entries")]
    [InlineData("vectors")]
    [InlineData("classifications")]
    [InlineData("endless lengths")]
    [InlineData("endless lengths, no data")]
    [InlineData("too many of a length")]
    [InlineData("no dimensions")]
    [InlineData("cut short")]
    public void AHeaderThatAsksForTooMuchIsRefusedAtOnce(string kind)
    {
        var file = VorbisFile(Setup(kind));
        Assert.True(file.Length < 10_000);

        var (error, allocated) = Run(() => CorpusFiles.Decode(file));

        Assert.Equal(SoundDecodeFailure.Damaged, Assert.IsType<SoundDecodeException>(error).Failure);
        Assert.True(allocated < MaxAllocated, $"Refusing it allocated {allocated >> 20} MB.");
    }

    [Theory]
    [InlineData("entries", "too much memory")]
    [InlineData("endless lengths, no data", "far past its end")]
    public void WhatTheCheckMissesIsStillStopped(string kind, string expected)
    {
        var file = VorbisFile(Setup(kind));

        var (error, _) = Run(() => new VorbisFileDecoder(new MemoryStream(file), checkSetup: false).Dispose());

        Assert.Contains(expected, Assert.IsType<InvalidDataException>(error).Message, StringComparison.Ordinal);
    }

    private static Action<BitWriter> Setup(string kind) => kind switch
    {
        // About 70 MB for each book.
        "entries" => bits => WriteSetup(bits, book => WriteEqualBook(book, dimensions: 1, lengthBits: 20), books: 10),
        "vectors" => bits => WriteSetup(bits, book =>
        {
            WriteEqualBook(book, dimensions: 1000, lengthBits: 16, lookupType: 1);
            book.Write(0, 32 + 32 + 4 + 1 + 1); // from, step, one bit for each value, not in sequence, the one value
        }),

        // Two classes for each of 16 partitions: 65,536 rows, about 6 MB for each residue.
        "classifications" => bits => WriteSetup(bits, book => WriteEqualBook(book, dimensions: 16, lengthBits: 16), residues: 64, classifications: 2),
        // A first length of 1, then only counts of 0.
        "endless lengths" => bits => WriteUnfinished(bits, entries: 100, (1, 1), (0, 5), (0, 20_000)),
        "endless lengths, no data" => bits => WriteUnfinished(bits, entries: 100, (1, 1)),
        "too many of a length" => bits => WriteUnfinished(bits, entries: 100, (1, 1), (7, 5), (127, 7)),
        "no dimensions" => bits => WriteSetup(bits, book => WriteEqualBook(book, dimensions: 0, lengthBits: 3)),
        "cut short" => bits => WriteUnfinished(bits, entries: 100_000),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // On a thread of its own: one that hangs cannot be stopped, and the test must still end.
    private static (Exception? Error, long Allocated) Run(Action decode)
    {
        Exception? error = null;
        long allocated = 0;
        var thread = new Thread(() =>
        {
            error = Record.Exception(decode);
            allocated = GC.GetAllocatedBytesForCurrentThread();
        })
        { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeLimit), "Still decoding.");
        return (error, allocated);
    }

    // 48 kHz stereo with blocks of 256 and 2048 frames, and three packets of silence.
    private static byte[] VorbisFile(Action<BitWriter> writeSetup)
    {
        byte[] identification = [1, .. "vorbis"u8, 0, 0, 0, 0, 2, 0x80, 0xBB, 0, 0, .. new byte[12], 0xB8, 1];
        byte[] comments = [3, .. "vorbis"u8, .. new byte[8], 1];
        var setup = new BitWriter();
        foreach (var value in "\u0005vorbis"u8)
        {
            setup.Write(value, 8);
        }

        writeSetup(setup);
        return OggFile.Join(
        [
            OggFile.Page(identification, 0, 0, flags: 2),
            OggFile.Page(comments, 1, 0),
            OggFile.Page([.. setup.Bytes], 2, 0),
            OggFile.Page([0], 3, 0),
            OggFile.Page([0], 4, 128),
            OggFile.Page([0], 5, 256, flags: 4),
        ]);
    }

    private static void WriteSetup(BitWriter bits, Action<BitWriter> writeBook, int books = 1, int residues = 1, int classifications = 1)
    {
        bits.Write(books - 1, 8);
        for (var i = 0; i < books; i++)
        {
            writeBook(bits);
        }

        bits.Write(0, 6 + 16); // the unused time domain transforms
        bits.Write(0, 6); // one floor
        bits.Write(1, 16);
        bits.Write(0, 5 + 2 + 4); // no partitions, a multiplier of 1, no range
        bits.Write(residues - 1, 6);
        for (var i = 0; i < residues; i++)
        {
            bits.Write(0, 16 + 24 + 24 + 24); // type, begin, end, partitions of one value
            bits.Write(classifications - 1, 6);
            bits.Write(0, 8); // the first book
            bits.Write(0, 4 * classifications); // no stages
        }

        bits.Write(0, 6 + 16); // one mapping
        bits.Write(0, 1 + 1 + 2); // one submap, no coupling
        bits.Write(0, 8 + 8 + 8); // the first floor and residue
        bits.Write(0, 6); // one mode
        bits.Write(0, 1 + 16 + 16 + 8); // short blocks, the first mapping
        bits.Write(1, 1);
    }

    // Lengths 1, 3, 3, 3 and 3. No entry has length 2, for which libvorbis too writes a count of 0.
    private static void WriteSmallBook(BitWriter bits)
    {
        WriteBookStart(bits, dimensions: 1, entries: 5);
        bits.Write(1, 1);
        bits.Write(0, 5);
        bits.Write(1, 3);
        bits.Write(0, 3);
        bits.Write(4, 3);
        bits.Write(0, 4); // no vectors
    }

    // 2^lengthBits entries, all with codewords of that length.
    private static void WriteEqualBook(BitWriter bits, int dimensions, int lengthBits, int lookupType = 0)
    {
        WriteBookStart(bits, dimensions, 1 << lengthBits);
        bits.Write(1, 1);
        bits.Write(lengthBits - 1, 5);
        bits.Write(1 << lengthBits, lengthBits + 1);
        bits.Write(lookupType, 4);
    }

    // One book whose codeword lengths are these numbers, and nothing after it.
    private static void WriteUnfinished(BitWriter bits, int entries, params (long Value, int Bits)[] lengths)
    {
        bits.Write(0, 8);
        WriteBookStart(bits, dimensions: 1, entries);
        foreach (var (value, count) in lengths)
        {
            bits.Write(value, count);
        }
    }

    private static void WriteBookStart(BitWriter bits, int dimensions, int entries)
    {
        bits.Write(0x564342, 24);
        bits.Write(dimensions, 16);
        bits.Write(entries, 24);
    }

    /// <summary>Writes numbers as Vorbis packs them, the lowest bit first.</summary>
    private sealed class BitWriter
    {
        private int _count;

        public List<byte> Bytes { get; } = [];

        public void Write(long value, int bits)
        {
            for (var i = 0; i < bits; i++, _count++)
            {
                if (_count % 8 == 0)
                {
                    Bytes.Add(0);
                }

                if (i < 64 && ((value >> i) & 1) != 0)
                {
                    Bytes[^1] |= (byte)(1 << (_count % 8));
                }
            }
        }
    }
}
