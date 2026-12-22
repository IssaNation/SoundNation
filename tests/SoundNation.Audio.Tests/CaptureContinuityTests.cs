using NAudio.CoreAudioApi;
using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Tests;

public sealed class CaptureContinuityTests
{
    private const int Packet = 480;

    [Fact]
    public void ASteadyStreamHasNoGaps()
    {
        var continuity = Feed(Enumerable.Range(0, 100).Select(i => (AudioClientBufferFlags.None, (long)i * Packet)));

        Assert.Equal(0, continuity.Discontinuities);
        Assert.Equal(0, continuity.PositionJumps);
    }

    [Fact]
    public void APacketWindowsFlagsAsAGapIsADiscontinuity()
    {
        var continuity = Feed([
            (AudioClientBufferFlags.None, 0),
            (AudioClientBufferFlags.None, Packet),
            (AudioClientBufferFlags.DataDiscontinuity, 2 * Packet),
            (AudioClientBufferFlags.None, 3 * Packet)]);

        Assert.Equal(1, continuity.Discontinuities);
    }

    [Fact]
    public void TheFlagOnTheFirstPacketIsTheStartNotAGap()
    {
        var continuity = Feed([(AudioClientBufferFlags.DataDiscontinuity, 0), (AudioClientBufferFlags.None, Packet)]);

        Assert.Equal(0, continuity.Discontinuities);
    }

    [Fact]
    public void APositionThatJumpsIsADiagnosticNotADiscontinuity()
    {
        // A microphone whose positions advance at 96 kHz against a 48 kHz stream jumps by two packets
        // every time. That must not count as a hundred glitches a second.
        var continuity = Feed(Enumerable.Range(0, 100).Select(i => (AudioClientBufferFlags.None, (long)i * 2 * Packet)));

        Assert.Equal(0, continuity.Discontinuities);
        Assert.Equal(99, continuity.PositionJumps);
    }

    [Fact]
    public void APositionFlaggedInvalidIsNotCompared()
    {
        // The second packet's position is garbage; neither it nor the next packet is compared with it.
        var continuity = Feed([
            (AudioClientBufferFlags.None, 0),
            (AudioClientBufferFlags.TimestampError, 0x7FFF_FFFF),
            (AudioClientBufferFlags.None, 2 * Packet),
            (AudioClientBufferFlags.None, 3 * Packet),
            (AudioClientBufferFlags.None, 10 * Packet)]);

        Assert.Equal(1, continuity.PositionJumps);
        Assert.Equal(0, continuity.Discontinuities);
    }

    [Fact]
    public void RecordingAPacketDoesNotAllocate()
    {
        var continuity = new CaptureContinuity();
        var position = 0L;

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                continuity.OnPacket(AudioClientBufferFlags.None, position, Packet);
                position += Packet;
            }
        });

        Assert.Equal(0, allocated);
    }

    private static CaptureContinuity Feed(IEnumerable<(AudioClientBufferFlags Flags, long Position)> packets)
    {
        var continuity = new CaptureContinuity();
        foreach (var (flags, position) in packets)
        {
            continuity.OnPacket(flags, position, Packet);
        }

        return continuity;
    }
}
