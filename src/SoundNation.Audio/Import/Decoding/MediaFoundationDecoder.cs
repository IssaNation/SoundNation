using System.Runtime.InteropServices;
using NAudio.Wave;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Reads files with Windows' own decoders: MP3, AAC, ALAC, FLAC, and whatever else Windows can open.
/// </summary>
internal sealed class MediaFoundationDecoder : ISoundDecoder
{
    // MF_E_INVALIDSTREAMNUMBER: there is no audio stream to select.
    private const int NoAudioStream = unchecked((int)0xC00D36B3);

    // A file that delivers less than this share of the length it states was cut short.
    private const double CompleteShare = 0.95;

    // Left, right, center, back center: the standard layout of four channels in AAC and ALAC. NAudio does
    // not show the channel mask Windows gives, so a rare AAC file with a layout of its own is taken for this
    // too. In FLAC, four channels are two in front and two behind.
    private const uint FourChannelMpegMask = 0x107;

    private readonly DetectedFormat _format;
    private readonly StreamMediaFoundationReader _reader;
    private readonly byte[] _buffer = new byte[64 * 1024];
    private int _buffered;
    private long _framesRead;
    private bool _ended;

    public MediaFoundationDecoder(Stream stream, DetectedFormat format)
    {
        _format = format;
        if (MediaFoundationSupport.UnavailableReason is { } reason)
        {
            throw DecodeMessages.DecoderUnavailable(format.Name, reason);
        }

        try
        {
            // Float output, and one reader for the whole file. Everything happens on the caller's thread.
            var settings = new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true, SingleReaderObject = true };
            _reader = new StreamMediaFoundationReader(stream, settings, format.MediaType);
            var length = _reader.TotalTime;

            // Some decoders correct their format with the first block: AAC announces 44.1 kHz stereo and
            // then turns out to be 22 kHz mono. So read a little, and only then look at the format.
            _buffered = _reader.Read(_buffer, 0, _reader.WaveFormat.BlockAlign);
            var output = _reader.WaveFormat;
            if (output.BitsPerSample != 32 || output.Encoding == WaveFormatEncoding.Pcm)
            {
                throw DecodeMessages.UnsupportedByWindows(format.Name, $"The decoder's output is {output}.");
            }

            if (output.Channels is < 1 or > 8)
            {
                throw DecodeMessages.UnsupportedChannels(output.Channels);
            }

            SampleRate = output.SampleRate;
            Speakers = SpeakerLayout.Wave(output.Channels, output.Channels == 4 && format.Name is "M4A" or "AAC" ? FourChannelMpegMask : 0);

            // MP3 and plain AAC files do not state their length; Windows guesses it from the bit rate.
            if (format.Name is "FLAC" or "M4A" && length > TimeSpan.Zero)
            {
                LengthFrames = (long)(length.TotalSeconds * SampleRate);
            }
        }
        catch (Exception exception)
        {
            _reader?.Dispose();
            if (exception is SoundDecodeException)
            {
                throw;
            }

            throw Explain(exception, format);
        }
    }

    /// <summary>
    /// What to change in a file's header before Windows sees it.
    /// </summary>
    /// <remarks>
    /// Windows' FLAC decoder hangs forever on a block larger than the maximum the header states (seen on
    /// Windows 11 with a damaged header). So the header states the largest maximum there is, 65,535
    /// frames, in bytes 10 and 11 of the file.
    /// </remarks>
    public static (long Position, byte[] Bytes) HeaderPatch(DetectedFormat format) =>
        format.Name == "FLAC" ? (10, [0xFF, 0xFF]) : (0, []);

    public int SampleRate { get; }

    public Speaker[] Speakers { get; }

    public long? LengthFrames { get; }

    public bool EndedEarly => _ended && _framesRead < LengthFrames * CompleteShare;

    public bool HasMoreStreams => false;

    public long DamagedFrames => 0;

    public int Read(Span<float> destination)
    {
        var frameLength = Speakers.Length * sizeof(float);
        var wanted = Math.Min(destination.Length * sizeof(float), _buffer.Length) / frameLength * frameLength;

        // The bytes left over from before are the beginning of what is wanted now.
        while (!_ended && _buffered < frameLength)
        {
            var read = _reader.Read(_buffer, _buffered, wanted - _buffered);
            _ended = read == 0;
            _buffered += read;
        }

        if (_reader.WaveFormat.SampleRate != SampleRate || _reader.WaveFormat.Channels != Speakers.Length)
        {
            throw DecodeMessages.UnsupportedByWindows(_format.Name, "The sample rate or channel count changes within the file.");
        }

        var frames = Math.Min(_buffered, wanted) / frameLength;
        var bytes = _buffer.AsSpan(0, frames * frameLength);
        MemoryMarshal.Cast<byte, float>(bytes).CopyTo(destination);
        _buffer.AsSpan(bytes.Length, _buffered - bytes.Length).CopyTo(_buffer);
        _buffered -= bytes.Length;
        _framesRead += frames;
        return frames;
    }

    public void Dispose() => _reader.Dispose();

    private static SoundDecodeException Explain(Exception exception, DetectedFormat format)
    {
        var detail = $"{exception.GetType().Name} 0x{exception.HResult:X8}: {exception.Message}";
        if (exception.HResult == NoAudioStream)
        {
            return DecodeMessages.NoAudio(detail, exception);
        }

        if (format.RequiredCodec is not { } codec)
        {
            return DecodeMessages.UnsupportedByWindows(format.Name, detail, exception);
        }

        return MediaFoundationSupport.CanDecode(codec)
            ? DecodeMessages.Damaged(detail, exception)
            : DecodeMessages.DecoderUnavailable(format.Name, $"Media Foundation has no {codec} decoder. {detail}", exception);
    }
}
