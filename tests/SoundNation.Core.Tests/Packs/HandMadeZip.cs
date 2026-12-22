using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text;

namespace SoundNation.Core.Tests.Packs;

/// <summary>
/// Writes a ZIP file byte by byte, so that it can lie wherever a stranger's file could.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "Streams in memory have nothing to free.")]
internal sealed class HandMadeZip
{
    private readonly MemoryStream _files = new();
    private readonly MemoryStream _directory = new();

    /// <summary>Gets or sets how many files the end record names. The true number if not set.</summary>
    public int? ClaimedEntries { get; set; }

    public int? ClaimedDirectoryBytes { get; set; }

    public int? ClaimedDirectoryStart { get; set; }

    /// <summary>Gets or sets what is between the list of files and the end record.</summary>
    public byte[] BeforeEndRecord { get; set; } = [];

    public string Comment { get; set; } = "";

    public ushort Disk { get; set; }

    public int Entries { get; private set; }

    public HandMadeZip Add(string name, string content) => Add(name, Encoding.UTF8.GetBytes(content));

    public HandMadeZip Add(string name, byte[] content, bool deflate = false, uint? claimedLength = null, ushort? method = null)
    {
        var data = deflate ? Deflate(content) : content;
        var start = (uint)_files.Length;
        using (var local = new BinaryWriter(_files, Encoding.UTF8, leaveOpen: true))
        {
            local.Write(0x04034b50u);
            WriteCommon(local);
            local.Write(Encoding.UTF8.GetBytes(name));
            local.Write(data);
        }

        using var central = new BinaryWriter(_directory, Encoding.UTF8, leaveOpen: true);
        central.Write(0x02014b50u);
        central.Write((ushort)20);
        WriteCommon(central);
        central.Write((ushort)0); // comment
        central.Write((ushort)0); // disk
        central.Write((ushort)0);
        central.Write(0u);
        central.Write(start);
        central.Write(Encoding.UTF8.GetBytes(name));
        Entries++;
        return this;

        void WriteCommon(BinaryWriter writer)
        {
            writer.Write((ushort)20);
            writer.Write((ushort)0x0800); // names are UTF-8
            writer.Write(method ?? (ushort)(deflate ? 8 : 0));
            writer.Write(0x00210000u); // 1 January 1980
            writer.Write(Crc32(content));
            writer.Write((uint)data.Length);
            writer.Write(claimedLength ?? (uint)content.Length);
            writer.Write((ushort)Encoding.UTF8.GetByteCount(name));
            writer.Write((ushort)0);
        }
    }

    public byte[] ToArray()
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file, Encoding.UTF8);
        writer.Write(_files.ToArray());
        writer.Write(_directory.ToArray());
        writer.Write(BeforeEndRecord);
        writer.Write(0x06054b50u);
        writer.Write(Disk);
        writer.Write(Disk);
        writer.Write((ushort)(ClaimedEntries ?? Entries));
        writer.Write((ushort)(ClaimedEntries ?? Entries));
        writer.Write((uint)(ClaimedDirectoryBytes ?? _directory.Length));
        writer.Write((uint)(ClaimedDirectoryStart ?? _files.Length));
        writer.Write((ushort)Comment.Length);
        writer.Write(Encoding.ASCII.GetBytes(Comment));
        writer.Flush();
        return file.ToArray();
    }

    private static byte[] Deflate(byte[] content)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(content);
        }

        return packed.ToArray();
    }

    // Slow and short.
    private static uint Crc32(byte[] content)
    {
        var crc = uint.MaxValue;
        foreach (var value in content)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
        }

        return ~crc;
    }
}
