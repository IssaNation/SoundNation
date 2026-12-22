using System.Buffers.Binary;
using Concentus.Structs;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Reads Ogg Opus files (RFC 7845) with the Concentus decoder. Always 48 kHz.
/// </summary>
internal sealed class OpusFileDecoder : ISoundDecoder
{
    // 120 ms, the longest packet Opus allows.
    private const int MaxPacketFrames = 5760;

    // Longer holes than 10 s are not filled with silence; the position after one is probably wrong too.
    private const long MaxFilledGap = 10 * AudioEngineFormat.SampleRate;

    private readonly OggReader _ogg;
    private readonly OpusDecoder? _decoder;
    private readonly OpusMSDecoder? _multistreamDecoder;
    private readonly int _channels;
    private readonly int _preSkip;
    private readonly float _gain;
    private readonly float[] _packetSamples;
    private readonly IEnumerator<ArraySegment<float>> _blocks;
    private ArraySegment<float> _block;

    public OpusFileDecoder(Stream stream)
    {
        _ogg = new OggReader(stream);
        if (_ogg.ReadGroup() is not { Packets: [var head, ..] } || head.Length < 19 || !head.AsSpan().StartsWith("OpusHead"u8))
        {
            throw DecodeMessages.Damaged("The Opus header is missing.");
        }

        // The high four bits of the version change only when the format does.
        if ((head[8] & 0xF0) != 0)
        {
            throw DecodeMessages.Unsupported("This Opus file uses a newer format than SoundNation knows.", $"OpusHead version {head[8]}.");
        }

        _channels = head[9];
        _preSkip = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(10));
        _gain = MathF.Pow(10, BinaryPrimitives.ReadInt16LittleEndian(head.AsSpan(16)) / (20 * 256f));
        var mappingFamily = head[18];

        // The constructors are marked obsolete in favour of OpusCodecFactory, but the factory looks for a
        // native opus.dll in the DLL search path first. These always use the managed decoder.
#pragma warning disable CS0618
        switch (mappingFamily)
        {
            case 0 when _channels is 1 or 2:
                _decoder = new OpusDecoder(AudioEngineFormat.SampleRate, _channels);
                break;
            case 1 when _channels is >= 1 and <= 8:
                var mapping = head.AsSpan(Math.Min(21, head.Length));
                if (mapping.Length < _channels || !IsValidMapping(head[19], head[20], mapping[.._channels]))
                {
                    throw DecodeMessages.Damaged("The Opus channel mapping is not valid.");
                }

                _multistreamDecoder = new OpusMSDecoder(AudioEngineFormat.SampleRate, _channels, head[19], head[20], mapping[.._channels].ToArray());
                break;
            case 0 or 1:
                throw DecodeMessages.Damaged($"Opus mapping family {mappingFamily} with {_channels} channels.");
            default:
                throw DecodeMessages.Unsupported("This Opus file has a channel layout that SoundNation cannot read.", $"Mapping family {mappingFamily}.");
        }
#pragma warning restore CS0618

        Speakers = SpeakerLayout.Vorbis(_channels);
        _packetSamples = new float[MaxPacketFrames * _channels];
        _blocks = Decode().GetEnumerator();
    }

    public int SampleRate => AudioEngineFormat.SampleRate;

    public Speaker[] Speakers { get; }

    // Only the last page tells, and finding it would mean reading the whole file first.
    public long? LengthFrames => null;

    public bool EndedEarly => !_ogg.ReachedLastPage;

    public bool HasMoreStreams => _ogg.HasMoreStreams;

    public long DamagedFrames { get; private set; }

    public int Read(Span<float> destination)
    {
        while (_block.Count == 0)
        {
            if (!_blocks.MoveNext())
            {
                return 0;
            }

            _block = _blocks.Current;
        }

        var frames = Math.Min(destination.Length, _block.Count) / _channels;
        _block.AsSpan(0, frames * _channels).CopyTo(destination);
        _block = _block[(frames * _channels)..];
        return frames;
    }

    public void Dispose()
    {
        _blocks.Dispose();
        _decoder?.Dispose();
        _multistreamDecoder?.Dispose();
    }

    /// <summary>
    /// The length of a packet in frames at 48 kHz, from its first two bytes (RFC 6716, section 3.1),
    /// or 0 when it is not valid.
    /// </summary>
    internal static int PacketFrames(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty)
        {
            return 0;
        }

        var configuration = packet[0] >> 3;
        var frameLength = configuration switch
        {
            < 12 => (configuration & 3) == 3 ? 2880 : 480 << (configuration & 3), // SILK: 10, 20, 40, 60 ms
            < 16 => 480 << (configuration & 1), // hybrid: 10, 20 ms
            _ => 120 << (configuration & 3), // CELT: 2.5, 5, 10, 20 ms
        };
        var count = (packet[0] & 3) switch
        {
            0 => 1,
            3 => packet.Length > 1 ? packet[1] & 0x3F : 0,
            _ => 2,
        };
        return frameLength * count <= MaxPacketFrames ? frameLength * count : 0;
    }

    private static bool IsValidMapping(int streams, int coupledStreams, ReadOnlySpan<byte> mapping)
    {
        // Up to 255 streams are legal, but each costs a whole decoder and eight channels need eight at most.
        if (streams is 0 or > 8 || coupledStreams > streams || streams + coupledStreams > 8)
        {
            return false;
        }

        foreach (var channel in mapping)
        {
            // 255 marks a silent channel.
            if (channel != 255 && channel >= streams + coupledStreams)
            {
                return false;
            }
        }

        return true;
    }

    // RFC 7845, section 4: a page's granule position counts the frames up to its end, the pre-skip
    // included. The first page tells where the stream starts, which is not 0 when it was cut out of a
    // longer one. The last page can end before its packets do; the rest is padding.
    private IEnumerable<ArraySegment<float>> Decode()
    {
        long position = -1;
        var skip = _preSkip;
        while (_ogg.ReadGroup() is { } group)
        {
            if (position < 0 && group.Packets.Count > 0 && group.Packets[0].AsSpan().StartsWith("OpusTags"u8))
            {
                continue;
            }

            var hasPosition = group.GranulePosition >= 0 && group.Packets.Count > 0;
            long pageFrames = group.Packets.Sum(packet => PacketFrames(packet));
            if (position < 0)
            {
                position = hasPosition ? Math.Max(0, group.GranulePosition - pageFrames) : 0;
            }

            if (group.FollowsLoss)
            {
                var gap = hasPosition ? group.GranulePosition - position - pageFrames : 0;
                DamagedFrames += Math.Clamp(gap, 1, MaxFilledGap);
                if (gap is > 0 and <= MaxFilledGap)
                {
                    position += gap;
                    foreach (var silence in Silence(gap))
                    {
                        yield return silence;
                    }
                }
            }

            var keep = group.IsLast && hasPosition ? Math.Max(0, group.GranulePosition - position) : long.MaxValue;
            foreach (var packet in group.Packets)
            {
                var frames = DecodePacket(packet);
                var from = Math.Min(skip, frames);
                var to = (int)Math.Min(frames, keep);
                skip -= from;
                keep -= to;
                if (to > from)
                {
                    yield return new ArraySegment<float>(_packetSamples, from * _channels, (to - from) * _channels);
                }
            }

            position = hasPosition ? group.GranulePosition : position + pageFrames;
        }
    }

    private IEnumerable<ArraySegment<float>> Silence(long frames)
    {
        Array.Clear(_packetSamples);
        for (; frames > 0; frames -= MaxPacketFrames)
        {
            yield return new ArraySegment<float>(_packetSamples, 0, (int)Math.Min(frames, MaxPacketFrames) * _channels);
        }
    }

    // Decodes into _packetSamples. A packet that cannot be decoded becomes silence of the same length.
    private int DecodePacket(byte[] packet)
    {
        var expected = PacketFrames(packet);
        try
        {
            var frames = expected == 0
                ? 0
                : _decoder?.Decode(packet, _packetSamples, MaxPacketFrames, false)
                    ?? _multistreamDecoder!.DecodeMultistream(packet, _packetSamples, MaxPacketFrames, false);
            if (frames > 0)
            {
                foreach (ref var sample in _packetSamples.AsSpan(0, frames * _channels))
                {
                    sample *= _gain;
                }

                return frames;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Concentus reports a bad packet with OpusException, but damaged data also makes it index
            // out of range. Either way only this packet is lost.
        }

        _packetSamples.AsSpan(0, expected * _channels).Clear();
        DamagedFrames += Math.Max(1, expected);
        return expected;
    }
}
