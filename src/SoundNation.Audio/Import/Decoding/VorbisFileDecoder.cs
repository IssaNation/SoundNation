using NVorbis;
using NVorbis.Contracts;
using IPacketProvider = NVorbis.Contracts.IPacketProvider;

namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// Reads Ogg Vorbis files: our own Ogg reader, and NVorbis for the packets.
/// </summary>
/// <remarks>
/// NVorbis has an Ogg reader too, but with it a last page whose position is too low, by damage or by a
/// careless cut, makes NVorbis loop forever. So this class never tells NVorbis where the sound ends, and
/// cuts off the padding after the end itself.
/// </remarks>
internal sealed class VorbisFileDecoder : ISoundDecoder
{
    private const int BlockFrames = 4096;

    private readonly PacketProvider _packets;
    private readonly StreamDecoder _decoder;
    private readonly float[] _buffer;
    private bool _ended;

    public VorbisFileDecoder(Stream stream)
    {
        _packets = new PacketProvider(new OggReader(stream));

        // Without clipping: a sound that decodes above full scale keeps its peaks, as with the other
        // decoders, and normalization turns it down.
        _decoder = new StreamDecoder(_packets) { ClipSamples = false };
        var channels = _decoder.Channels;
        if (channels is 0 or > 8)
        {
            throw DecodeMessages.UnsupportedChannels(channels);
        }

        // NVorbis 0.10.5 and 1.0.0-rc.2 decode 6-channel streams wrongly, with peaks far above full scale.
        if (channels == 6)
        {
            throw DecodeMessages.SixChannelVorbis();
        }

        Speakers = SpeakerLayout.Vorbis(channels);
        _buffer = new float[BlockFrames * channels];
    }

    public int SampleRate => _decoder.SampleRate;

    public Speaker[] Speakers { get; }

    // Only the last page tells, and finding it would mean reading the whole file first.
    public long? LengthFrames => null;

    public bool EndedEarly => !_packets.Ogg.ReachedLastPage;

    public bool HasMoreStreams => _packets.Ogg.HasMoreStreams;

    public long DamagedFrames => 0;

    public int Read(Span<float> destination)
    {
        if (_ended)
        {
            return 0;
        }

        var channels = Speakers.Length;
        var wanted = Math.Min(destination.Length / channels, BlockFrames);
        var frames = _decoder.Read(_buffer, 0, wanted * channels) / channels;
        if (_packets.End is { } end && _decoder.SamplePosition >= end)
        {
            // The last block goes on after the end.
            frames = (int)Math.Max(0, frames - (_decoder.SamplePosition - end));
            _ended = true;
        }

        _buffer.AsSpan(0, frames * channels).CopyTo(destination);
        return frames;
    }

    public void Dispose() => _decoder.Dispose();

    /// <summary>Hands the packets of an Ogg file to NVorbis.</summary>
    private sealed class PacketProvider(OggReader ogg) : IPacketProvider
    {
        // A comment header without comments: type 3, "vorbis", an empty vendor name, no comments, the
        // end mark. NVorbis would reserve memory for as many comments as a damaged header claims.
        private static readonly byte[] EmptyComments = [3, .. "vorbis"u8, 0, 0, 0, 0, 0, 0, 0, 0, 1];

        private readonly Queue<Packet> _queue = new();
        private int _packetsRead;

        public OggReader Ogg => ogg;

        /// <summary>The position after the last frame, once the last page was read.</summary>
        public long? End { get; private set; }

        public bool CanSeek => false;

        public int StreamSerial => 0;

        public IPacket? PeekNextPacket()
        {
            while (_queue.Count == 0)
            {
                if (ogg.ReadGroup() is not { } group)
                {
                    return null;
                }

                var hasPosition = group.GranulePosition >= 0;
                for (var i = 0; i < group.Packets.Count; i++)
                {
                    _queue.Enqueue(new Packet(_packetsRead++ == 1 ? EmptyComments : group.Packets[i])
                    {
                        // From the positions NVorbis learns where a stream that was cut out of a longer
                        // one starts. The last page's does not fit its last packet.
                        GranulePosition = hasPosition && !group.IsLast && i == group.Packets.Count - 1 ? group.GranulePosition : null,
                        IsResync = group.FollowsLoss && i == 0,
                    });
                }

                if (group.IsLast && hasPosition)
                {
                    End = group.GranulePosition;
                }
            }

            return _queue.Peek();
        }

        public IPacket? GetNextPacket()
        {
            var packet = PeekNextPacket();
            _queue.TryDequeue(out _);
            return packet;
        }

        public long SeekTo(long granulePos, int preRoll, GetPacketGranuleCount getPacketGranuleCount) => throw new NotSupportedException();

        public long GetGranuleCount() => throw new NotSupportedException();
    }

    private sealed class Packet(byte[] data) : DataPacket
    {
        private int _position;

        protected override int TotalBits => data.Length * 8;

        public override void Reset()
        {
            _position = 0;
            base.Reset();
        }

        protected override int ReadNextByte() => _position < data.Length ? data[_position++] : -1;
    }
}
