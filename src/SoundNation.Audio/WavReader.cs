using System.Buffers.Binary;

namespace SoundNation.Audio;

/// <summary>
/// A minimal WAV reader for 48 kHz files: 8, 16, 24 or 32-bit PCM or 32-bit float, mono or stereo,
/// including WAVE_FORMAT_EXTENSIBLE. Mono is copied to both channels.
/// </summary>
/// <remarks>
/// A stand-in until milestone M1 brings full decoding (MP3, OGG, FLAC and others) and resampling.
/// Files at other sample rates are rejected rather than played at the wrong speed. Memory is sized
/// by the audio actually there, never by the length the header claims, and a data length of 0 or
/// 0xFFFFFFFF (a header never finished, or one written to a pipe) means the audio runs to the end.
/// </remarks>
public static class WavReader
{
    /// <summary>
    /// The longest sound accepted: 30 minutes, about 690 MB in memory.
    /// </summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(30);

    private const ushort FormatPcm = 1;
    private const ushort FormatIeeeFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;
    private const int ChunkHeaderLength = 8;
    private const int CopyBufferLength = 64 * 1024;

    // The KSDATAFORMAT_SUBTYPE GUIDs share this tail; their first two bytes hold the format tag.
    private static readonly byte[] SubFormatTail =
        [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];

    /// <summary>
    /// Reads a WAV file into a clip.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <returns>The decoded clip.</returns>
    /// <exception cref="InvalidDataException">The file is not a valid WAV file.</exception>
    /// <exception cref="NotSupportedException">The file is valid but in a format this reader does not handle.</exception>
    public static SoundClip Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>
    /// Reads WAV data from a stream into a clip. The stream is read from its current position.
    /// </summary>
    /// <param name="stream">The WAV data.</param>
    /// <returns>The decoded clip.</returns>
    /// <exception cref="InvalidDataException">The data is not a valid WAV file.</exception>
    /// <exception cref="NotSupportedException">The data is valid but in a format this reader does not handle.</exception>
    public static SoundClip Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        Span<byte> header = stackalloc byte[12];
        if (!TryReadExactly(stream, header)
            || !header[..4].SequenceEqual("RIFF"u8)
            || !header[8..12].SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("Not a WAV file: the RIFF/WAVE header is missing.");
        }

        WavSampleFormat? format = null;
        Span<byte> chunkHeader = stackalloc byte[ChunkHeaderLength];
        while (TryReadExactly(stream, chunkHeader))
        {
            var chunkLength = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);
            if (chunkHeader[..4].SequenceEqual("fmt "u8))
            {
                format = ReadFormat(stream, chunkLength);
            }
            else if (chunkHeader[..4].SequenceEqual("data"u8))
            {
                if (format is null)
                {
                    throw new InvalidDataException("The WAV data chunk comes before its format chunk.");
                }

                return ReadSamples(stream, format.Value, chunkLength);
            }
            else
            {
                Skip(stream, chunkLength + (chunkLength & 1));
            }
        }

        throw new InvalidDataException("The WAV file has no data chunk.");
    }

    private static WavSampleFormat ReadFormat(Stream stream, uint chunkLength)
    {
        if (chunkLength is < 16 or > 1024)
        {
            throw new InvalidDataException("The WAV format chunk has an invalid length.");
        }

        Span<byte> chunk = stackalloc byte[(int)chunkLength];
        if (!TryReadExactly(stream, chunk))
        {
            throw new InvalidDataException("The WAV format chunk is cut short.");
        }

        Skip(stream, chunkLength & 1);

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
        var sampleRate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
        var blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]);
        var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);

        if (tag == FormatExtensible)
        {
            if (chunk.Length < 40 || !chunk[26..40].SequenceEqual(SubFormatTail))
            {
                throw new NotSupportedException("This WAV file uses an extensible format that is not PCM or float.");
            }

            tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);
        }

        var isFloat = tag switch
        {
            FormatPcm when bitsPerSample is 8 or 16 or 24 or 32 => false,
            FormatIeeeFloat when bitsPerSample == 32 => true,
            _ => throw new NotSupportedException(
                $"WAV format {tag} with {bitsPerSample}-bit samples is not supported; use 8 to 32-bit PCM or 32-bit float."),
        };

        if (channels is not (1 or 2))
        {
            throw new NotSupportedException($"WAV files with {channels} channels are not supported; use mono or stereo.");
        }

        if (sampleRate != AudioEngineFormat.SampleRate)
        {
            throw new NotSupportedException(
                $"The WAV file is {sampleRate} Hz; only {AudioEngineFormat.SampleRate} Hz is supported until resampling arrives.");
        }

        if (blockAlign != channels * (bitsPerSample / 8))
        {
            throw new InvalidDataException("The WAV block alignment does not match its channels and sample size.");
        }

        return new WavSampleFormat(channels, bitsPerSample / 8, isFloat);
    }

    private static SoundClip ReadSamples(Stream stream, WavSampleFormat format, uint dataLength)
    {
        const int Channels = AudioEngineFormat.ChannelCount;
        var frameLength = format.Channels * format.BytesPerSample;
        long maxFrames = AudioEngineFormat.ToFrames(MaxDuration);

        // 0 is a header that was never finished and 0xFFFFFFFF one written to a pipe (ffmpeg does):
        // either way the audio runs to the end of the file.
        var toEnd = dataLength is 0 or uint.MaxValue;
        var frameLimit = toEnd ? maxFrames + 1 : dataLength / frameLength;
        if (frameLimit > maxFrames && !toEnd)
        {
            throw TooLong();
        }

        // The header's length is not trusted with the allocation: a file of a few bytes can declare
        // 30 minutes. A seekable stream says how much is really there; otherwise the buffer grows
        // with what is read.
        long capacityFrames;
        if (stream.CanSeek)
        {
            frameLimit = Math.Min(frameLimit, Math.Max(0, stream.Length - stream.Position) / frameLength);
            if (frameLimit > maxFrames)
            {
                throw TooLong();
            }

            capacityFrames = frameLimit;
        }
        else
        {
            capacityFrames = Math.Min(frameLimit, AudioEngineFormat.SampleRate);
        }

        var samples = new float[capacityFrames * Channels];
        var buffer = new byte[CopyBufferLength - (CopyBufferLength % frameLength)];
        long framesRead = 0;
        while (framesRead < frameLimit)
        {
            var wanted = (int)Math.Min(buffer.Length / frameLength, frameLimit - framesRead) * frameLength;
            var got = ReadUpTo(stream, buffer.AsSpan(0, wanted));
            var frames = got / frameLength;
            if (framesRead + frames > maxFrames)
            {
                throw TooLong();
            }

            if ((framesRead + frames) * Channels > samples.Length)
            {
                Array.Resize(ref samples, (int)(Math.Min(Math.Max(samples.Length / Channels * 2, framesRead + frames), maxFrames) * Channels));
            }

            Convert(buffer.AsSpan(0, frames * frameLength), format, samples.AsSpan((int)(framesRead * Channels)));
            framesRead += frames;
            if (got < wanted)
            {
                // The end of the file, or a truncated one: keep the whole frames that are there.
                break;
            }
        }

        if (samples.Length != framesRead * Channels)
        {
            Array.Resize(ref samples, (int)(framesRead * Channels));
        }

        return SoundClip.FromOwnedSamples(samples);
    }

    private static NotSupportedException TooLong() => new($"The sound is longer than {MaxDuration.TotalMinutes} minutes.");

    private static void Convert(ReadOnlySpan<byte> source, WavSampleFormat format, Span<float> destination)
    {
        var sampleCount = source.Length / format.BytesPerSample;
        for (var i = 0; i < sampleCount; i++)
        {
            var value = Decode(source.Slice(i * format.BytesPerSample, format.BytesPerSample), format);
            if (format.Channels == 1)
            {
                destination[2 * i] = value;
                destination[(2 * i) + 1] = value;
            }
            else
            {
                destination[i] = value;
            }
        }
    }

    private static float Decode(ReadOnlySpan<byte> sample, WavSampleFormat format) => format.BytesPerSample switch
    {
        1 => (sample[0] - 128) / 128f,
        2 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f,
        3 => ((sample[0] << 8) | (sample[1] << 16) | (sample[2] << 24)) / 2147483648f,
        _ when format.IsFloat => SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(sample)),
        _ => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648f,
    };

    // A float file can hold NaN or infinity; play those as silence rather than poisoning the mix.
    private static float SanitizeFloat(float value) => float.IsFinite(value) ? value : 0f;

    private static bool TryReadExactly(Stream stream, Span<byte> buffer) => ReadUpTo(stream, buffer) == buffer.Length;

    private static int ReadUpTo(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static void Skip(Stream stream, uint length)
    {
        if (length == 0)
        {
            return;
        }

        if (stream.CanSeek)
        {
            stream.Seek(length, SeekOrigin.Current);
            return;
        }

        Span<byte> scratch = stackalloc byte[512];
        var remaining = (long)length;
        while (remaining > 0)
        {
            var read = stream.Read(scratch[..(int)Math.Min(scratch.Length, remaining)]);
            if (read == 0)
            {
                return;
            }

            remaining -= read;
        }
    }
}
