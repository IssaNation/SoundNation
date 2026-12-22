using System.Buffers.Binary;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Reads the packets of the first logical stream in an Ogg file (RFC 3533).
/// </summary>
/// <remarks>
/// A page with a wrong checksum is skipped and the search goes on at the next page, so damage costs
/// only the pages it touches. Memory grows only with data that is really there.
/// </remarks>
internal sealed class OggReader
{
    public const int PageHeaderLength = 27;

    private const int MaxPageLength = PageHeaderLength + 255 + (255 * 255);
    private const int MaxPacketLength = 16 * 1024 * 1024;

    // Each damaged page costs a checksum over up to 64 KB, so a file made of nothing else would take ages.
    private const int MaxDamagedPages = 1000;

    private const byte ContinuedFlag = 1;
    private const byte FirstPageFlag = 2;
    private const byte LastPageFlag = 4;

    private static readonly uint[] CrcTable = CreateCrcTable();

    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[2 * MaxPageLength];
    private readonly List<byte> _partial = [];
    private int _start;
    private int _end;
    private int _damagedPages;
    private uint? _serial;
    private uint _nextSequence;
    private bool _pastFirstPage;
    private bool _followsLoss;

    public OggReader(Stream stream)
    {
        _stream = stream;
    }

    /// <summary>Whether the page that ends the stream was read.</summary>
    public bool ReachedLastPage { get; private set; }

    /// <summary>Whether another stream follows. Final once <see cref="ReadGroup"/> returned null.</summary>
    public bool HasMoreStreams { get; private set; }

    /// <summary>Reads the next page that ends a packet or the stream, or null at the end.</summary>
    public OggPacketGroup? ReadGroup()
    {
        while (TryReadPage(out var page))
        {
            var flags = page[5];
            var serial = BinaryPrimitives.ReadUInt32LittleEndian(page[14..]);
            var isFirstPage = (flags & FirstPageFlag) != 0;

            // Streams that play together all start before any of them continues, so a first page after
            // that begins another sound.
            if (isFirstPage && _pastFirstPage)
            {
                HasMoreStreams = true;
                return null;
            }

            if (_serial is null && isFirstPage)
            {
                _serial = serial;
                _nextSequence = BinaryPrimitives.ReadUInt32LittleEndian(page[18..]);
            }

            if (serial != _serial || ReachedLastPage)
            {
                continue;
            }

            _pastFirstPage |= !isFirstPage;
            var packets = TakePackets(page, flags);
            ReachedLastPage = (flags & LastPageFlag) != 0;
            if (packets.Count > 0 || ReachedLastPage)
            {
                var group = new OggPacketGroup(packets, BinaryPrimitives.ReadInt64LittleEndian(page[6..]), ReachedLastPage, _followsLoss);
                _followsLoss = false;
                return group;
            }
        }

        return null;
    }

    /// <summary>The checksum of a page, whose own checksum field counts as zero.</summary>
    internal static uint PageCrc(ReadOnlySpan<byte> page)
    {
        var crc = Crc(0, page[..22]);
        crc = Crc(crc, [0, 0, 0, 0]);
        return Crc(crc, page[26..]);
    }

    private List<byte[]> TakePackets(ReadOnlySpan<byte> page, byte flags)
    {
        var sequence = BinaryPrimitives.ReadUInt32LittleEndian(page[18..]);
        if (sequence != _nextSequence)
        {
            _followsLoss = true;
            _partial.Clear();
        }

        _nextSequence = unchecked(sequence + 1);

        // A page that continues a packet whose beginning was lost starts with a piece to throw away.
        var isContinued = (flags & ContinuedFlag) != 0;
        var skipFirst = isContinued && _partial.Count == 0;
        if (!isContinued)
        {
            _partial.Clear();
        }

        var packets = new List<byte[]>();
        var segments = page.Slice(PageHeaderLength, page[26]);
        var body = page[(PageHeaderLength + segments.Length)..];
        foreach (var length in segments)
        {
            if (!skipFirst)
            {
                _partial.AddRange(body[..length]);
            }

            body = body[length..];
            if (length < 255)
            {
                // A segment shorter than 255 bytes ends its packet.
                if (!skipFirst)
                {
                    packets.Add([.. _partial]);
                    _partial.Clear();
                }

                skipFirst = false;
            }
        }

        return _partial.Count <= MaxPacketLength
            ? packets
            : throw new InvalidDataException("An Ogg packet is larger than 16 MB.");
    }

    // Finds the next intact page. The span is valid until the next call.
    private bool TryReadPage(out ReadOnlySpan<byte> page)
    {
        while (Fill(PageHeaderLength))
        {
            var data = _buffer.AsSpan(_start, _end - _start);
            var at = data.IndexOf("OggS"u8);
            if (at != 0)
            {
                // Keep three bytes, which could be the beginning of the next page's mark.
                _start += at > 0 ? at : data.Length - 3;
                continue;
            }

            if (TryTakePage(out page))
            {
                return true;
            }

            if (++_damagedPages > MaxDamagedPages)
            {
                throw new InvalidDataException("Too many damaged Ogg pages.");
            }

            _start += 4;
        }

        page = default;
        return false;
    }

    // Takes the page that starts at _start, if it is whole and its checksum fits.
    private bool TryTakePage(out ReadOnlySpan<byte> page)
    {
        page = default;
        var length = PageHeaderLength + _buffer[_start + 26];
        if (!Fill(length))
        {
            return false;
        }

        foreach (var segment in _buffer.AsSpan(_start + PageHeaderLength, length - PageHeaderLength))
        {
            length += segment;
        }

        if (!Fill(length))
        {
            return false;
        }

        var candidate = _buffer.AsSpan(_start, length);
        if (candidate[4] != 0 || PageCrc(candidate) != BinaryPrimitives.ReadUInt32LittleEndian(candidate[22..]))
        {
            return false;
        }

        page = candidate;
        _start += length;
        return true;
    }

    // Makes at least this many bytes available from _start on, if the file has them.
    private bool Fill(int count)
    {
        if (_end - _start >= count)
        {
            return true;
        }

        _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
        _end -= _start;
        _start = 0;
        _end += _stream.ReadAtLeast(_buffer.AsSpan(_end), count - _end, throwOnEndOfStream: false);
        return _end >= count;
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc = (crc << 8) ^ CrcTable[(byte)(crc >> 24) ^ value];
        }

        return crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < 256; i++)
        {
            var value = i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value << 1) ^ ((value & 0x80000000) != 0 ? 0x04C11DB7u : 0u);
            }

            table[i] = value;
        }

        return table;
    }
}
