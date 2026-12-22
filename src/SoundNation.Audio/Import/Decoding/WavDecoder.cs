using System.Buffers.Binary;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Reads WAV files with 8, 16, 24 or 32-bit PCM or 32 or 64-bit float samples, including
/// WAVE_FORMAT_EXTENSIBLE.
/// </summary>
/// <remarks>
/// Our own because it is small, works without Media Foundation, and Media Foundation misreads 64-bit
/// float. The length in the header is not trusted: a data length of 0 or 0xFFFFFFFF (a header never
/// finished, or one written to a pipe) means the audio runs to the end of the file. Only when another
/// chunk follows a length of 0 is there really no audio.
/// </remarks>
internal sealed class WavDecoder : ISoundDecoder
{
    public const ushort FormatPcm = 1;
    public const ushort FormatIeeeFloat = 3;
    public const ushort FormatExtensible = 0xFFFE;

    private const int ChunkHeaderLength = 8;

    // The KSDATAFORMAT_SUBTYPE GUIDs share this tail; their first two bytes hold the format tag.
    private static readonly byte[] SubFormatTail =
        [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];

    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[64 * 1024];
    private int _bytesPerSample;
    private bool _isFloat;
    private long _remainingFrames;

    public WavDecoder(Stream stream)
    {
        _stream = stream;
        Span<byte> header = stackalloc byte[12];
        if (!TryReadExactly(header) || !header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8))
        {
            throw DecodeMessages.Damaged("The RIFF/WAVE header is missing.");
        }

        Span<byte> chunk = stackalloc byte[ChunkHeaderLength];
        while (TryReadExactly(chunk))
        {
            long length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var next = stream.Position + length + (length & 1);
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                ReadFormat(length);
            }
            else if (chunk[..4].SequenceEqual("data"u8))
            {
                if (Speakers.Length == 0)
                {
                    throw DecodeMessages.Damaged("The data chunk comes before the format chunk.");
                }

                FindLength(length);
                return;
            }

            stream.Position = next;
        }

        throw DecodeMessages.Damaged("There is no data chunk.");
    }

    public int SampleRate { get; private set; }

    public Speaker[] Speakers { get; private set; } = [];

    public long? LengthFrames { get; private set; }

    public bool EndedEarly { get; private set; }

    public bool HasMoreStreams => false;

    public long DamagedFrames => 0;

    private int FrameLength => Speakers.Length * _bytesPerSample;

    public int Read(Span<float> destination)
    {
        var frames = (int)Math.Min(Math.Min(destination.Length / Speakers.Length, _buffer.Length / FrameLength), _remainingFrames);
        var bytes = _buffer.AsSpan(0, frames * FrameLength);

        // Fewer whole frames than wanted means that the file was cut short while it was read.
        frames = _stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) / FrameLength;
        _remainingFrames -= frames;
        Decode(bytes[..(frames * FrameLength)], destination);
        return frames;
    }

    public void Dispose()
    {
    }

    private void ReadFormat(long length)
    {
        if (length < 16)
        {
            throw DecodeMessages.Damaged("The format chunk is too short.");
        }

        // A longer chunk holds nothing we need after the extensible part.
        Span<byte> buffer = stackalloc byte[40];
        var chunk = buffer[..(int)Math.Min(length, buffer.Length)];
        if (!TryReadExactly(chunk))
        {
            throw DecodeMessages.Damaged("The format chunk is cut short.");
        }

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
        var blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]);
        var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
        uint channelMask = 0;
        SampleRate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);

        if (tag == FormatExtensible)
        {
            if (chunk.Length < 40 || !chunk[26..40].SequenceEqual(SubFormatTail))
            {
                throw DecodeMessages.UnsupportedWave("The extensible format is neither PCM nor float.");
            }

            channelMask = BinaryPrimitives.ReadUInt32LittleEndian(chunk[20..]);
            tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);
        }

        _isFloat = tag switch
        {
            FormatPcm when bitsPerSample is 8 or 16 or 24 or 32 => false,
            FormatIeeeFloat when bitsPerSample is 32 or 64 => true,
            _ => throw DecodeMessages.UnsupportedWave($"Format {tag} with {bitsPerSample}-bit samples."),
        };
        _bytesPerSample = bitsPerSample / 8;

        if (channels is 0 or > 8)
        {
            throw DecodeMessages.UnsupportedChannels(channels);
        }

        if (blockAlign != channels * _bytesPerSample)
        {
            throw DecodeMessages.Damaged("The block alignment does not match the channels and sample size.");
        }

        Speakers = SpeakerLayout.Wave(channels, channelMask);
    }

    private void FindLength(long declaredBytes)
    {
        var present = Math.Max(0, _stream.Length - _stream.Position) / FrameLength;
        if (declaredBytes == 0 && IsAtChunk())
        {
            present = 0;
        }

        var declared = declaredBytes is 0 or uint.MaxValue ? present : declaredBytes / FrameLength;
        _remainingFrames = Math.Min(declared, present);
        LengthFrames = _remainingFrames;
        EndedEarly = present < declared;
    }

    // Whether the next bytes look like the header of a chunk that fits in the file: a name in ASCII and a
    // length. Sound that begins like this is loud from its first sample and next to impossible.
    private bool IsAtChunk()
    {
        var start = _stream.Position;
        Span<byte> chunk = stackalloc byte[ChunkHeaderLength];
        var isChunk = TryReadExactly(chunk)
            && !chunk[..4].ContainsAnyExceptInRange((byte)' ', (byte)'~')
            && BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]) <= _stream.Length - _stream.Position;
        _stream.Position = start;
        return isChunk;
    }

    private void Decode(ReadOnlySpan<byte> bytes, Span<float> destination)
    {
        var size = _bytesPerSample;
        for (var i = 0; i < bytes.Length / size; i++)
        {
            var sample = bytes.Slice(i * size, size);
            destination[i] = size switch
            {
                1 => (sample[0] - 128) / 128f,
                2 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f,
                3 => ((sample[0] << 8) | (sample[1] << 16) | (sample[2] << 24)) / 2147483648f,
                4 when _isFloat => BinaryPrimitives.ReadSingleLittleEndian(sample),
                4 => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648f,
                _ => (float)BinaryPrimitives.ReadDoubleLittleEndian(sample),
            };
        }
    }

    private bool TryReadExactly(Span<byte> buffer) =>
        _stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) == buffer.Length;
}
