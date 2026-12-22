using System.Buffers.Binary;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Tests.Import;

/// <summary>Takes Ogg files apart and puts them together again.</summary>
internal static class OggFile
{
    /// <summary>The whole pages of a file.</summary>
    public static List<byte[]> Pages(byte[] file)
    {
        var pages = new List<byte[]>();
        for (var at = 0; at < file.Length; at += pages[^1].Length)
        {
            var segments = file.AsSpan(at + OggReader.PageHeaderLength, file[at + 26]);
            var length = OggReader.PageHeaderLength + segments.Length;
            foreach (var segment in segments)
            {
                length += segment;
            }

            pages.Add(file[at..(at + length)]);
        }

        return pages;
    }

    public static byte[] Join(IEnumerable<byte[]> pages) => [.. pages.SelectMany(page => page)];

    /// <summary>A page that holds one whole packet, which must be shorter than 255 * 255 bytes.</summary>
    public static byte[] Page(byte[] packet, uint sequence, long granulePosition, byte flags = 0)
    {
        var segments = (packet.Length / 255) + 1;
        var page = new byte[OggReader.PageHeaderLength + segments + packet.Length];
        "OggS"u8.CopyTo(page);
        page[5] = flags;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), granulePosition);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(18), sequence);
        page[26] = (byte)segments;
        page.AsSpan(OggReader.PageHeaderLength, segments - 1).Fill(255);
        page[OggReader.PageHeaderLength + segments - 1] = (byte)(packet.Length % 255);
        packet.CopyTo(page, OggReader.PageHeaderLength + segments);
        return WithChecksum(page);
    }

    /// <summary>The page with its checksum made right again.</summary>
    public static byte[] WithChecksum(byte[] page)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), OggReader.PageCrc(page));
        return page;
    }

    /// <summary>An Opus file with every packet on a page of its own, so that losing a page costs 20 ms.</summary>
    /// <param name="file">The Opus file to take the packets from.</param>
    /// <param name="startGranule">How far the positions are moved, as in a file cut out of a longer one.</param>
    public static List<byte[]> OnePacketPerPage(byte[] file, long startGranule = 0)
    {
        var reader = new OggReader(new MemoryStream(file));
        var packets = new List<byte[]>();
        long end = 0;
        while (reader.ReadGroup() is { } group)
        {
            packets.AddRange(group.Packets);
            end = group.GranulePosition;
        }

        var pages = new List<byte[]>();
        long position = 0;
        for (var i = 0; i < packets.Count; i++)
        {
            var isHeader = i < 2;
            var isLast = i == packets.Count - 1;
            position += isHeader ? 0 : OpusFileDecoder.PacketFrames(packets[i]);
            var granule = isHeader ? 0 : startGranule + (isLast ? end : position);
            pages.Add(Page(packets[i], (uint)i, granule, flags: (byte)(i == 0 ? 2 : isLast ? 4 : 0)));
        }

        return pages;
    }
}
