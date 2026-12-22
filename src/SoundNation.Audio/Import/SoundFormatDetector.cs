using System.Buffers.Binary;
using SoundNation.Core.Localization;

namespace SoundNation.Audio.Import;

/// <summary>
/// Works out what a file is from its contents. The file name is never trusted: it only gives a warning
/// when it does not fit.
/// </summary>
public static class SoundFormatDetector
{
    // How far into the file (or past its tags) the search for the first MPEG frame goes.
    private const int ProbeLength = 256 * 1024;

    // Tags in front of the sound. Real files have one, sometimes two.
    private const int MaxTags = 16;

    private const int Id3HeaderLength = 10;

    private static readonly DetectedFormat Wave = new("WAV", SoundDecoderKind.Wave) { Extensions = [".wav", ".wave", ".bwf"] };
    private static readonly DetectedFormat Vorbis = new("Ogg Vorbis", SoundDecoderKind.Vorbis) { Extensions = [".ogg", ".oga"] };
    private static readonly DetectedFormat Opus = new("Opus", SoundDecoderKind.Opus) { Extensions = [".opus", ".ogg", ".oga"] };
    private static readonly DetectedFormat Mp3 = Windows("MP3", "audio/mpeg", "MP3", ".mp3", ".mpga");
    private static readonly DetectedFormat Aac = Windows("AAC", "audio/aac", "AAC", ".aac", ".adts");
    private static readonly DetectedFormat Flac = Windows("FLAC", "audio/flac", "FLAC", ".flac");
    private static readonly DetectedFormat Mp4 = Windows("M4A", "audio/mp4", "AAC", ".m4a", ".mp4", ".m4b", ".m4r", ".m4v", ".mov", ".3gp");

    // Not advertised: these work when Windows can decode them.
    private static readonly DetectedFormat OtherMpeg = Windows("MPEG audio", "audio/mpeg", null, ".mp2", ".mp1", ".mpa", ".mp3");
    private static readonly DetectedFormat OtherWave = Windows("WAV", null, null, ".wav", ".wave", ".bwf", ".rf64");
    private static readonly DetectedFormat Asf = Windows("WMA", null, null, ".wma", ".asf", ".wmv");
    private static readonly DetectedFormat Matroska = Windows("WebM", null, null, ".webm", ".mka", ".mkv");

    /// <summary>
    /// Gets the file name extensions of the formats SoundNation advertises, in lower case with the dot.
    /// Use it to pick the sound files in a folder; whether one can be read depends on its contents.
    /// </summary>
    public static IReadOnlyList<string> AdvertisedExtensions { get; } = [".wav", ".mp3", ".ogg", ".oga", ".opus", ".flac", ".m4a", ".aac"];

    /// <summary>
    /// Detects the format of a file.
    /// </summary>
    /// <param name="stream">The file, which must be seekable. Read from its beginning; its position is restored.</param>
    /// <returns>The format. For a file that cannot be decoded, its decoder is <see cref="SoundDecoderKind.None"/>.</returns>
    public static DetectedFormat Detect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var position = stream.Position;
        try
        {
            return DetectFromStart(stream);
        }
        finally
        {
            stream.Position = position;
        }
    }

    private static DetectedFormat DetectFromStart(Stream stream)
    {
        var length = stream.Length;
        if (length == 0)
        {
            return Refuse("empty file", SoundDecodeFailure.NoAudio, Texts.File_Empty);
        }

        var buffer = new byte[(int)Math.Min(ProbeLength, length)];
        long offset = 0;
        var tagged = false;
        ReadOnlySpan<byte> head = [];
        for (var tags = 0; tags < MaxTags; tags++)
        {
            stream.Position = offset;
            head = buffer.AsSpan(0, stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false));
            if (!head.StartsWith("ID3"u8))
            {
                break;
            }

            tagged = true;
            if (Id3Length(head) is not { } tagLength || offset + tagLength >= length)
            {
                // The tag's size cannot be right, so look for the first frame inside it.
                return FindFrames(head, Math.Min(Id3HeaderLength, head.Length), offset, length) ?? NothingAfterTag();
            }

            offset += tagLength;
        }

        var format = MatchSignature(head);
        return format is not null
            ? format with { AudioOffset = offset }
            : FindFrames(head, 0, offset, length) ?? (tagged ? NothingAfterTag() : Refuse("unknown file", SoundDecodeFailure.NotAudio, Texts.File_NotRecognized));
    }

    private static DetectedFormat? MatchSignature(ReadOnlySpan<byte> head)
    {
        if (HasForm(head, "RIFF"u8, "WAVE"u8))
        {
            return HoldsPlainSamples(head) ? Wave : OtherWave;
        }

        if (HasForm(head, "RF64"u8, "WAVE"u8) || HasForm(head, "BW64"u8, "WAVE"u8))
        {
            return OtherWave;
        }

        if (head.StartsWith("OggS"u8))
        {
            return MatchOgg(head);
        }

        if (head.StartsWith("fLaC"u8))
        {
            return Flac;
        }

        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            // HEIC and AVIF pictures use the same container as MP4.
            var brand = head[8..12];
            return brand.StartsWith("hei"u8) || brand.StartsWith("hev"u8) || brand.StartsWith("avi"u8) || brand.SequenceEqual("mif1"u8)
                ? NotASound("HEIC or AVIF image", Texts.File_IsHeicImage)
                : Mp4;
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11]))
        {
            return Asf;
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
        {
            return Matroska;
        }

        if (HasForm(head, "FORM"u8, "AIFF"u8) || HasForm(head, "FORM"u8, "AIFC"u8))
        {
            return Refuse("AIFF", SoundDecodeFailure.UnsupportedFormat, Texts.File_Aiff);
        }

        if (head.StartsWith("MThd"u8))
        {
            return Refuse("MIDI", SoundDecodeFailure.NotAudio, Texts.File_Midi);
        }

        return MatchOtherFile(head);
    }

    // The files people drop by mistake, named so that the message helps.
    private static DetectedFormat? MatchOtherFile(ReadOnlySpan<byte> head)
    {
        return true switch
        {
            _ when head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) => NotASound("PNG image", Texts.File_IsImage.With("PNG")),
            _ when head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) => NotASound("JPEG image", Texts.File_IsImage.With("JPEG")),
            _ when head.StartsWith("GIF8"u8) => NotASound("GIF image", Texts.File_IsImage.With("GIF")),
            _ when HasForm(head, "RIFF"u8, "WEBP"u8) => NotASound("WebP image", Texts.File_IsImage.With("WebP")),
            _ when HasForm(head, "RIFF"u8, "AVI "u8) => NotASound("AVI video", Texts.File_IsAviVideo),
            _ when head.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]) => NotASound("ZIP archive or Office document", Texts.File_IsArchive),
            _ when head.StartsWith("%PDF"u8) => NotASound("PDF document", Texts.File_IsPdf),
            _ => null,
        };
    }

    private static bool HasForm(ReadOnlySpan<byte> head, ReadOnlySpan<byte> group, ReadOnlySpan<byte> type) =>
        head.Length >= 12 && head[..4].SequenceEqual(group) && head[8..12].SequenceEqual(type);

    // Whether our own reader takes this WAV file. When the format chunk is not found it does too, and
    // says what is wrong.
    private static bool HoldsPlainSamples(ReadOnlySpan<byte> head)
    {
        long at = 12;
        while (at + 8 + 26 <= head.Length)
        {
            var chunk = head[(int)at..];
            var length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (chunk.StartsWith("fmt "u8))
            {
                var tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk[8..]);
                if (tag == Decoding.WavDecoder.FormatExtensible && length >= 26)
                {
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk[(8 + 24)..]);
                }

                return tag is Decoding.WavDecoder.FormatPcm or Decoding.WavDecoder.FormatIeeeFloat;
            }

            at += 8 + length + (length & 1);
        }

        return true;
    }

    private static DetectedFormat MatchOgg(ReadOnlySpan<byte> head)
    {
        // The first packet of the first page names the codec. It follows the 27-byte page header and the
        // table of segment lengths.
        const int PageHeaderLength = 27;
        var packet = head.Length > PageHeaderLength ? head[Math.Min(PageHeaderLength + head[PageHeaderLength - 1], head.Length)..] : [];
        if (packet.StartsWith("OpusHead"u8))
        {
            return Opus;
        }

        if (packet.StartsWith("\u0001vorbis"u8))
        {
            return Vorbis;
        }

        return packet.StartsWith("\u007FFLAC"u8)
            ? Refuse("FLAC in Ogg", SoundDecodeFailure.UnsupportedFormat, Texts.File_OggFlac)
            : Refuse("Ogg", SoundDecodeFailure.UnsupportedFormat, Texts.File_OtherOgg);
    }

    // The whole length of an ID3v2 tag, or null when its header is not valid.
    private static long? Id3Length(ReadOnlySpan<byte> head)
    {
        if (head.Length < Id3HeaderLength || ((head[6] | head[7] | head[8] | head[9]) & 0x80) != 0)
        {
            return null;
        }

        // Seven bits per byte, so that the size never looks like a frame header. Flag 0x10: a footer follows.
        var size = (head[6] << 21) | (head[7] << 14) | (head[8] << 7) | head[9];
        return Id3HeaderLength + size + ((head[5] & 0x10) != 0 ? Id3HeaderLength : 0);
    }

    // Looks for MPEG audio or ADTS AAC, which have no file header: only frames, each starting with a
    // short pattern that random data has too. So several frames must follow each other.
    private static DetectedFormat? FindFrames(ReadOnlySpan<byte> head, int from, long headOffset, long fileLength)
    {
        var reachesEnd = headOffset + head.Length >= fileLength;
        for (var at = from; at < head.Length; at++)
        {
            var next = head[at..].IndexOf((byte)0xFF);
            if (next < 0)
            {
                return null;
            }

            at += next;
            if (IsFrameChain(head[at..], reachesEnd))
            {
                var format = (head[at + 1] & 0x06) switch
                {
                    0x00 => Aac,
                    0x02 => Mp3,
                    _ => OtherMpeg,
                };
                return format with { AudioOffset = headOffset + at };
            }
        }

        return null;
    }

    private static bool IsFrameChain(ReadOnlySpan<byte> data, bool reachesEnd)
    {
        const int Enough = 3;
        var first = data;
        for (var frames = 0; frames < Enough; frames++)
        {
            var length = FrameLength(data);
            if (length == 0 || !IsSameKind(first, data))
            {
                // Two frames are enough when the data runs out in the third, as is one that ends exactly
                // with the file.
                return data.Length < 6 && (frames == 2 || (frames == 1 && data.IsEmpty && reachesEnd));
            }

            if (frames == 0 && length > data.Length)
            {
                return false;
            }

            data = data[Math.Min(length, data.Length)..];
        }

        return true;
    }

    // Version, layer and sample rate do not change within a file.
    private static bool IsSameKind(ReadOnlySpan<byte> first, ReadOnlySpan<byte> other) =>
        ((first[1] ^ other[1]) & 0xFE) == 0 && ((first[2] ^ other[2]) & 0x0C) == 0;

    // The length of the frame that starts here, or 0 when none does.
    private static int FrameLength(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || data[0] != 0xFF || (data[1] & 0xE0) != 0xE0)
        {
            return 0;
        }

        var layer = (data[1] >> 1) & 3;
        if (layer == 0)
        {
            // ADTS: twelve sync bits, a sample rate index below 13 and a 13-bit frame length.
            var length = ((data[3] & 3) << 11) | (data[4] << 3) | (data[5] >> 5);
            return (data[1] & 0xF0) == 0xF0 && ((data[2] >> 2) & 0x0F) < 13 && length >= 7 ? length : 0;
        }

        var version = (data[1] >> 3) & 3; // 0: MPEG-2.5, 1: reserved, 2: MPEG-2, 3: MPEG-1.
        var rateIndex = (data[2] >> 2) & 3;
        var bitRateIndex = data[2] >> 4;
        if (version == 1 || rateIndex == 3 || bitRateIndex is 0 or 15)
        {
            return 0;
        }

        ReadOnlySpan<int> rates = [44_100, 48_000, 32_000];
        var rate = rates[rateIndex] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
        var padding = (data[2] >> 1) & 1;
        ReadOnlySpan<short> kilobits = (version == 3, layer) switch
        {
            (true, 3) => [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
            (true, 2) => [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
            (true, _) => [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
            (false, 3) => [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
            _ => [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
        };
        var bitRate = kilobits[bitRateIndex] * 1000;
        return layer switch
        {
            3 => ((12 * bitRate / rate) + padding) * 4,
            1 when version != 3 => (72 * bitRate / rate) + padding,
            _ => (144 * bitRate / rate) + padding,
        };
    }

    private static DetectedFormat Windows(string name, string? mediaType, string? requiredCodec, params string[] extensions) =>
        new(name, SoundDecoderKind.MediaFoundation) { MediaType = mediaType, RequiredCodec = requiredCodec, Extensions = extensions };

    private static DetectedFormat NothingAfterTag() => Refuse("MP3", SoundDecodeFailure.Damaged, Texts.File_TagWithoutSound);

    private static DetectedFormat NotASound(string name, string message) => Refuse(name, SoundDecodeFailure.NotAudio, message);

    private static DetectedFormat Refuse(string name, SoundDecodeFailure failure, string message) =>
        new(name, SoundDecoderKind.None) { Refusal = failure, RefusalMessage = message };
}
