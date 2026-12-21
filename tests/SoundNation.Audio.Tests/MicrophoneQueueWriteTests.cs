using SoundNation.Audio.Realtime;
using SoundNation.Audio.Wasapi;

namespace SoundNation.Audio.Tests;

/// <summary>
/// How the capture thread writes each microphone packet into the outputs' queues and counts what did
/// not fit (<see cref="WasapiMicrophoneInput.WriteToQueues"/>).
/// </summary>
public sealed class MicrophoneQueueWriteTests
{
    private const int Packet = 480;

    [Fact]
    public void APacketGoesIntoEveryQueue()
    {
        var me = new AudioRingBuffer(4 * Packet);
        var others = new AudioRingBuffer(4 * Packet);

        var dropped = WasapiMicrophoneInput.WriteToQueues(TestAudio.Ramp(Packet), [me, others]);

        Assert.Equal(0, dropped);
        Assert.Equal(Packet, me.AvailableToRead);
        Assert.Equal(Packet, others.AvailableToRead);
    }

    [Fact]
    public void AFullQueueOfAPlayingOutputCountsTheFramesThatDidNotFit()
    {
        var me = new AudioRingBuffer(4 * Packet);
        var others = new AudioRingBuffer(Packet + 100);
        WasapiMicrophoneInput.WriteToQueues(TestAudio.Ramp(Packet), [me, others]);

        var dropped = WasapiMicrophoneInput.WriteToQueues(TestAudio.Ramp(Packet), [me, others]);

        Assert.Equal(Packet - 100, dropped);
        Assert.Equal(2 * Packet, me.AvailableToRead);
    }

    [Fact]
    public void TheQueueOfAStoppedOutputIsSkippedAndNotCounted()
    {
        // The me output's device went away: nothing reads its queue, which filled up before the
        // output stopped. Every later packet must not count as an overrun.
        var me = new AudioRingBuffer(Packet);
        var others = new AudioRingBuffer(100 * Packet);
        var meReader = new DriftCorrector(me, 1, 1);
        me.Write(TestAudio.Ramp(Packet));
        meReader.Close();

        for (var packet = 0; packet < 100; packet++)
        {
            Assert.Equal(0, WasapiMicrophoneInput.WriteToQueues(TestAudio.Ramp(Packet), [me, others]));
        }

        Assert.True(me.IsReaderClosed);
        Assert.Equal(Packet, me.AvailableToRead);
        Assert.Equal(100 * Packet, others.AvailableToRead);
    }

    [Fact]
    public void WritingDoesNotAllocate()
    {
        var me = new AudioRingBuffer(4 * Packet);
        var others = new AudioRingBuffer(4 * Packet);
        others.CloseReader();
        AudioRingBuffer[] queues = [me, others];
        var packet = TestAudio.Ramp(Packet);
        var output = new float[2 * Packet];

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                WasapiMicrophoneInput.WriteToQueues(packet, queues);
                me.Read(output);
            }
        });

        Assert.Equal(0, allocated);
    }
}
