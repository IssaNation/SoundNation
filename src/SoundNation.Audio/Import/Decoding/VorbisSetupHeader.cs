using NVorbis.Contracts;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Checks the setup header of a Vorbis stream (Vorbis I specification, section 4.2.4) before NVorbis
/// builds its tables from it.
/// </summary>
/// <remarks>
/// NVorbis believes the sizes in the header: a few bytes can ask for gigabytes, and a list of codeword
/// lengths that never ends keeps it busy forever. This reads the same bits, up to the last part that sizes
/// anything, and refuses what no encoder makes. The limits are for the whole stream and at least ten times
/// what ffmpeg's two encoders (libvorbis and its own) need at any rate and quality: 11,241 codebook
/// entries, 60,710 vector values and 400 numbers in the classification tables.
/// </remarks>
internal static class VorbisSetupHeader
{
    private const int MaxEntries = 1 << 17;
    private const int MaxVectorValues = 1 << 20;
    private const int MaxClassificationNumbers = 1 << 20;
    private const int MaxCodewordLength = 32;

    // What a row of a classification table costs besides its numbers, counted in numbers.
    private const int RowOverhead = 8;

    /// <exception cref="SoundDecodeException">The header is damaged or asks for too much.</exception>
    public static void Check(IPacket packet)
    {
        foreach (var expected in "\u0005vorbis"u8)
        {
            if (Read(packet, 8) != expected)
            {
                throw DecodeMessages.Damaged("The Vorbis setup header is missing.");
            }
        }

        var books = ReadCodebooks(packet);

        // Unused by Vorbis.
        for (var i = Read(packet, 6); i >= 0; i--)
        {
            Read(packet, 16);
        }

        for (var i = Read(packet, 6); i >= 0; i--)
        {
            SkipFloor(packet);
        }

        long numbers = 0;
        for (var i = Read(packet, 6); i >= 0; i--)
        {
            numbers += ReadResidue(packet, books);
            Limit(numbers, MaxClassificationNumbers, "classification numbers");
        }

        // The mappings and modes that follow are few and small whatever they say.
    }

    private static (int Dimensions, int Entries)[] ReadCodebooks(IPacket packet)
    {
        var books = new (int Dimensions, int Entries)[Read(packet, 8) + 1];
        long allEntries = 0;
        long allValues = 0;
        for (var i = 0; i < books.Length; i++)
        {
            if (Read(packet, 24) != 0x564342)
            {
                throw DecodeMessages.Damaged("A Vorbis codebook does not start with its mark.");
            }

            var dimensions = Read(packet, 16);
            var entries = Read(packet, 24);
            books[i] = (dimensions, entries);
            if (dimensions == 0)
            {
                throw DecodeMessages.Damaged("A Vorbis codebook has no dimensions.");
            }

            allEntries += entries;
            Limit(allEntries, MaxEntries, "codebook entries");
            SkipCodewordLengths(packet, entries);

            var lookupType = Read(packet, 4);
            if (lookupType == 0)
            {
                continue;
            }

            if (lookupType > 2)
            {
                throw DecodeMessages.Damaged($"A Vorbis codebook has lookup type {lookupType}.");
            }

            allValues += (long)entries * dimensions;
            Limit(allValues, MaxVectorValues, "vector values");
            Read(packet, 32);
            Read(packet, 32);
            var valueBits = Read(packet, 4) + 1;
            Read(packet, 1);
            for (var j = lookupType == 1 ? LatticeValues(entries, dimensions) : entries * dimensions; j > 0; j--)
            {
                Read(packet, valueBits);
            }
        }

        return books;
    }

    private static void SkipCodewordLengths(IPacket packet, int entries)
    {
        if (Read(packet, 1) == 0)
        {
            var isSparse = Read(packet, 1) == 1;
            for (var i = 0; i < entries; i++)
            {
                if (!isSparse || Read(packet, 1) == 1)
                {
                    Read(packet, 5);
                }
            }

            return;
        }

        // How many entries have each length, from the shortest up. A length that no entry has is stored as
        // a count of 0, also by libvorbis, so only the length can tell that the list never ends.
        var length = Read(packet, 5) + 1;
        for (var done = 0; done < entries; length++)
        {
            var count = Read(packet, BitLength(entries - done));
            if (length > MaxCodewordLength || count > entries - done)
            {
                throw DecodeMessages.Damaged("The codeword lengths of a Vorbis codebook are not valid.");
            }

            done += count;
        }
    }

    private static void SkipFloor(IPacket packet)
    {
        switch (Read(packet, 16))
        {
            case 0:
                // Order, rate, map size, amplitude bits and offset, then the books.
                Read(packet, 8);
                Read(packet, 16);
                Read(packet, 16);
                Read(packet, 6);
                Read(packet, 8);
                for (var i = Read(packet, 4); i >= 0; i--)
                {
                    Read(packet, 8);
                }

                break;
            case 1:
                SkipFloor1(packet);
                break;
            case var type:
                throw DecodeMessages.Damaged($"A Vorbis floor has type {type}.");
        }
    }

    private static void SkipFloor1(IPacket packet)
    {
        var partitionClasses = new int[Read(packet, 5)];
        foreach (ref var partitionClass in partitionClasses.AsSpan())
        {
            partitionClass = Read(packet, 4);
        }

        var classDimensions = new int[partitionClasses.DefaultIfEmpty(-1).Max() + 1];
        foreach (ref var dimensions in classDimensions.AsSpan())
        {
            dimensions = Read(packet, 3) + 1;
            var subclassBits = Read(packet, 2);
            if (subclassBits > 0)
            {
                Read(packet, 8);
            }

            for (var i = 0; i < 1 << subclassBits; i++)
            {
                Read(packet, 8);
            }
        }

        Read(packet, 2);
        var rangeBits = Read(packet, 4);
        for (var i = partitionClasses.Sum(partitionClass => classDimensions[partitionClass]); i > 0; i--)
        {
            Read(packet, rangeBits);
        }
    }

    // Returns how many numbers the table has that NVorbis makes of the classification book.
    private static long ReadResidue(IPacket packet, (int Dimensions, int Entries)[] books)
    {
        // Type, begin, end and partition size.
        Read(packet, 16);
        Read(packet, 24);
        Read(packet, 24);
        Read(packet, 24);
        var classifications = Read(packet, 6) + 1;
        var book = Read(packet, 8);
        if (book >= books.Length)
        {
            throw DecodeMessages.Damaged("A Vorbis residue names a codebook that does not exist.");
        }

        var stages = 0;
        for (var i = 0; i < classifications; i++)
        {
            stages += int.PopCount(Read(packet, 3));
            stages += Read(packet, 1) == 1 ? int.PopCount(Read(packet, 5)) : 0;
        }

        for (; stages > 0; stages--)
        {
            Read(packet, 8);
        }

        // NVorbis refuses a table with more rows than the book has entries.
        var (dimensions, entries) = books[book];
        var rows = Math.Min(Math.Pow(classifications, dimensions), entries);
        return (long)rows * (dimensions + RowOverhead);
    }

    // The largest number whose power is not above the entries: the values on each axis of a lattice.
    private static int LatticeValues(int entries, int dimensions)
    {
        var values = 0;
        while (Math.Pow(values + 1, dimensions) <= entries)
        {
            values++;
        }

        return values;
    }

    private static int BitLength(int value) => 32 - int.LeadingZeroCount(value);

    private static void Limit(long count, int max, string what)
    {
        if (count > max)
        {
            throw DecodeMessages.Damaged($"The Vorbis setup header asks for more than {max} {what}.");
        }
    }

    // The bits as NVorbis reads them. Past the end it would read zeros without end.
    private static int Read(IPacket packet, int bits)
    {
        var value = (int)packet.ReadBits(bits);
        return packet.IsShort ? throw DecodeMessages.Damaged("The Vorbis setup header is cut short.") : value;
    }
}
