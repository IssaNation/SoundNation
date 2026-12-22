using System.Buffers.Binary;
using System.Text;

namespace SoundNation.Audio.Tests.Import;

/// <summary>Builds WAV files in memory.</summary>
internal static class WavFile
{
    private static readonly byte[] SubFormatTail =
        [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];

    /// <param name="tag">The format tag: 1 for PCM, 3 for float, 0xFFFE for the extensible format.</param>
    /// <param name="channels">The number of channels.</param>
    /// <param name="bits">The bits per sample.</param>
    /// <param name="data">The content of the data chunk.</param>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="subFormat">With the extensible format: the real format tag.</param>
    /// <param name="channelMask">With the extensible format: the channel mask.</param>
    /// <param name="extraChunk">Whether to put an unknown chunk of odd length first.</param>
    /// <param name="dataLength">The length the data chunk claims, when it is not the real one.</param>
    public static byte[] Create(
        ushort tag,
        ushort channels,
        ushort bits,
        byte[] data,
        int sampleRate = 48000,
        ushort subFormat = 0,
        uint channelMask = 3,
        bool extraChunk = false,
        uint? dataLength = null)
    {
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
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
            writer.Write(subFormat != 0 ? 40 : 16);
            writer.Write(tag);
            writer.Write(channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * blockAlign);
            writer.Write(blockAlign);
            writer.Write(bits);
            if (subFormat != 0)
            {
                writer.Write((ushort)22);
                writer.Write(bits);
                writer.Write(channelMask);
                writer.Write(subFormat);
                writer.Write(SubFormatTail);
            }

            writer.Write("data"u8);
            writer.Write(dataLength ?? (uint)data.Length);
            writer.Write(data);
        }

        return stream.ToArray();
    }

    /// <summary>A 32-bit float file.</summary>
    public static byte[] FromFloats(ReadOnlySpan<float> samples, ushort channels = 2, int sampleRate = 48000)
    {
        var data = new byte[samples.Length * sizeof(float)];
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * sizeof(float)), samples[i]);
        }

        return Create(tag: 3, channels, bits: 32, data, sampleRate);
    }

    /// <summary>A 16-bit file.</summary>
    public static byte[] FromShorts(ReadOnlySpan<short> samples, ushort channels = 2, int sampleRate = 48000)
    {
        var data = new byte[samples.Length * sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * sizeof(short)), samples[i]);
        }

        return Create(tag: 1, channels, bits: 16, data, sampleRate);
    }
}
