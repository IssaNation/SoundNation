using NAudio.CoreAudioApi;

namespace SoundNation.Audio.Endpoints;

/// <summary>
/// Watches the packets of a capture stream for gaps. Written by the capture thread only, read by any
/// thread; it allocates nothing.
/// </summary>
/// <remarks>
/// <para>
/// A gap is what Windows reports itself: AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY on a packet. That is
/// the glitch counter.
/// </para>
/// <para>
/// A device position that jumps by well over one packet is counted apart, as a diagnostic only. It
/// may be a gap Windows did not flag, but Microsoft does not document the unit of the position under
/// automatic format conversion, and a device at another rate than the stream could advance it by
/// more than a packet every time. A position flagged AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR is not
/// valid, so neither it nor the packet after it is compared.
/// </para>
/// </remarks>
internal sealed class CaptureContinuity
{
    private long _packets;
    private long _discontinuities;
    private long _positionJumps;
    private long _lastPosition;
    private int _lastFrames;
    private bool _lastPositionValid;

    /// <summary>Gets the number of packets Windows flagged as following a gap. The first packet is not counted.</summary>
    public long Discontinuities => Volatile.Read(ref _discontinuities);

    /// <summary>Gets the number of packets whose device position advanced by well over the packet before. A diagnostic, not a glitch count.</summary>
    public long PositionJumps => Volatile.Read(ref _positionJumps);

    /// <summary>Records one non-empty packet.</summary>
    public void OnPacket(AudioClientBufferFlags flags, long devicePosition, int frames)
    {
        var positionValid = (flags & AudioClientBufferFlags.TimestampError) == 0;

        // The first packet after the stream starts can carry the flag; that is the start, not a gap.
        if (_packets > 0)
        {
            if ((flags & AudioClientBufferFlags.DataDiscontinuity) != 0)
            {
                Volatile.Write(ref _discontinuities, _discontinuities + 1);
            }

            if (positionValid && _lastPositionValid && devicePosition - _lastPosition > (_lastFrames * 3 / 2) + 2)
            {
                Volatile.Write(ref _positionJumps, _positionJumps + 1);
            }
        }

        _lastPosition = devicePosition;
        _lastFrames = frames;
        _lastPositionValid = positionValid;
        _packets++;
    }
}
