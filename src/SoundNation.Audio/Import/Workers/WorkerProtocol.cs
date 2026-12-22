using System.Buffers.Binary;
using System.Text;
using SoundNation.Audio.Import.Decoding;

namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// What the app and a process that decodes say to each other. A message is one byte for its kind, four for the length of
/// the rest, and the rest.
/// </summary>
/// <remarks>
/// The process can have been taken over by the file it reads. So its messages hold only samples, codes and numbers, and
/// have the smallest limits that work.
/// </remarks>
internal static class WorkerProtocol
{
    /// <summary>Grows with each change here. Both sides are the same program, except in the Lab.</summary>
    public const byte Version = 2;

    public const int HeaderBytes = 5;

    /// <summary>The largest picture file to draw.</summary>
    public const int MaxPictureBytes = 20 * 1024 * 1024;

    /// <summary>The width and the height before the pixels of a picture.</summary>
    public const int PictureSizeBytes = 4;

    /// <summary>The largest picture that comes back.</summary>
    public const int MaxDrawnBytes = PictureSizeBytes + (DrawnPicture.MaxSide * DrawnPicture.MaxSide * DrawnPicture.PixelBytes);

    /// <summary>The most samples in one message.</summary>
    public const int MaxSamples = 16 * 1024;

    private const int MaxWarnings = 8;
    private const int MaxDetailLength = 200;

    /// <summary>
    /// Gets the length that the rest of a message may have.
    /// </summary>
    public static (int Min, int Max) Lengths(MessageKind kind) => kind switch
    {
        MessageKind.Hello => (1, 1),
        MessageKind.DecodeSound => (16, 16),
        MessageKind.DrawPicture => (0, MaxPictureBytes),
        MessageKind.Samples => (sizeof(float), MaxSamples * sizeof(float)),
        MessageKind.SoundEnd => (6, 6 + (MaxWarnings * 9)),
        MessageKind.Refused => (6, 6 + (MaxDetailLength * 3)),
        MessageKind.FileError => (4, 4),
        MessageKind.NoMemory => (0, 0),
        MessageKind.Picture => (PictureSizeBytes + DrawnPicture.PixelBytes, MaxDrawnBytes),
        MessageKind.PictureRefused => (1, 1),
        _ => (0, -1),
    };

    public static void WriteHeader(Span<byte> message, MessageKind kind, int length)
    {
        message[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(message[1..], length);
    }

    public static void Write(Stream stream, MessageKind kind, ReadOnlySpan<byte> content)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        WriteHeader(header, kind, content.Length);
        stream.Write(header);
        stream.Write(content);
    }

    public static byte[] ForSound(long file, TimeSpan maxDuration)
    {
        var content = new byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(content, file);
        BinaryPrimitives.WriteInt64LittleEndian(content.AsSpan(8), maxDuration.Ticks);
        return content;
    }

    public static (long File, TimeSpan MaxDuration) ReadForSound(ReadOnlySpan<byte> content) =>
        (BinaryPrimitives.ReadInt64LittleEndian(content), TimeSpan.FromTicks(BinaryPrimitives.ReadInt64LittleEndian(content[8..])));

    public static byte[] ForPicture(DrawnPicture picture)
    {
        var content = new byte[PictureSizeBytes + picture.Pixels.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(content, (ushort)picture.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(content.AsSpan(2), (ushort)picture.Height);
        picture.Pixels.CopyTo(content, PictureSizeBytes);
        return content;
    }

    /// <exception cref="WorkerFailedException">It makes no sense.</exception>
    public static DrawnPicture ReadPicture(ReadOnlySpan<byte> content)
    {
        var width = BinaryPrimitives.ReadUInt16LittleEndian(content);
        var height = BinaryPrimitives.ReadUInt16LittleEndian(content[2..]);
        var pixels = content[PictureSizeBytes..];
        return width is > 0 and <= DrawnPicture.MaxSide && height is > 0 and <= DrawnPicture.MaxSide && pixels.Length == width * height * DrawnPicture.PixelBytes
            ? new(width, height, pixels.ToArray())
            : throw WorkerFailedException.BadAnswer();
    }

    public static byte[] ForSoundEnd(SoundFileDecoder.SourceInfo info)
    {
        var content = new byte[6 + (info.Warnings.Count * 9)];
        content[0] = FormatNumber(format => format == info.Format with { AudioOffset = 0 });
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(1), info.SampleRate);
        content[5] = (byte)info.Channels;
        for (var i = 0; i < info.Warnings.Count; i++)
        {
            var warning = content.AsSpan(6 + (i * 9));
            warning[0] = (byte)info.Warnings[i].Kind;
            BinaryPrimitives.WriteInt64LittleEndian(warning[1..], info.Warnings[i].Number);
        }

        return content;
    }

    /// <exception cref="WorkerFailedException">It makes no sense.</exception>
    public static SoundFileDecoder.SourceInfo ReadSoundEnd(ReadOnlySpan<byte> content)
    {
        var sampleRate = BinaryPrimitives.ReadInt32LittleEndian(content[1..]);
        var channels = content[5];
        if (content[0] >= SoundFormatDetector.Decodable.Count
            || sampleRate is < SoundConverter.MinSampleRate or > SoundConverter.MaxSampleRate
            || channels is < 1 or > 8
            || (content.Length - 6) % 9 != 0)
        {
            throw WorkerFailedException.BadAnswer();
        }

        var warnings = new List<SoundDecodeWarning>();
        for (var rest = content[6..]; rest.Length > 0; rest = rest[9..])
        {
            var number = Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(rest[1..]));
            warnings.Add(DecodeMessages.Warning((SoundDecodeWarningKind)rest[0], number) ?? throw WorkerFailedException.BadAnswer());
        }

        return new(SoundFormatDetector.Decodable[content[0]], sampleRate, channels, warnings);
    }

    public static byte[] ForRefused(SoundDecodeException exception)
    {
        var detail = exception.TechnicalDetail ?? "";
        var text = Encoding.UTF8.GetBytes(detail[..Math.Min(detail.Length, MaxDetailLength)]);
        var content = new byte[6 + text.Length];
        content[0] = (byte)exception.Problem;
        content[1] = FormatNumber(format => format.Name == exception.Format);
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(2), exception.Number);
        text.CopyTo(content, 6);
        return content;
    }

    /// <summary>
    /// Makes the exception again. Its message to the user has nothing from the other process but a number.
    /// </summary>
    public static SoundDecodeException ReadRefused(ReadOnlySpan<byte> content, TimeSpan maxDuration)
    {
        // An unknown problem is damage, and an unknown format has no name.
        var format = content[1] < SoundFormatDetector.Decodable.Count ? SoundFormatDetector.Decodable[content[1]].Name : "";
        var detail = string.Concat(Encoding.UTF8.GetString(content[6..]).Take(MaxDetailLength).Select(letter => char.IsControl(letter) ? ' ' : letter));
        return DecodeMessages.Create(
            (DecodeProblem)content[0],
            detail.Length > 0 ? detail : null,
            format: format,
            number: Math.Max(0, BinaryPrimitives.ReadInt32LittleEndian(content[2..])),
            max: maxDuration);
    }

    private static byte FormatNumber(Func<DetectedFormat, bool> isIt)
    {
        var formats = SoundFormatDetector.Decodable;
        for (byte i = 0; i < formats.Count; i++)
        {
            if (isIt(formats[i]))
            {
                return i;
            }
        }

        return byte.MaxValue;
    }
}
