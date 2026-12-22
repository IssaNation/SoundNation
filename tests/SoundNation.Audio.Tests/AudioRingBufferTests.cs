using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Tests;

public sealed class AudioRingBufferTests
{
    [Fact]
    public void FramesComeOutAsTheyWentIn()
    {
        var ring = new AudioRingBuffer(16);

        Assert.Equal(10, ring.Write(TestAudio.Ramp(10)));
        Assert.Equal(10, ring.AvailableToRead);

        var output = new float[20];
        Assert.Equal(10, ring.Read(output));
        Assert.Equal(TestAudio.Ramp(10), output);
        Assert.Equal(0, ring.AvailableToRead);
    }

    [Fact]
    public void ARingIsReadUntilItsReaderClosesIt()
    {
        var ring = new AudioRingBuffer(16);
        Assert.False(ring.IsReaderClosed);

        ring.CloseReader();

        Assert.True(ring.IsReaderClosed);
    }

    [Fact]
    public void AWriteThatDoesNotFitStoresWhatFits()
    {
        var ring = new AudioRingBuffer(8);

        Assert.Equal(8, ring.Write(TestAudio.Ramp(12)));
        Assert.Equal(0, ring.Write(TestAudio.Ramp(1)));

        var output = new float[16];
        Assert.Equal(8, ring.Read(output));
        Assert.Equal(TestAudio.Ramp(8), output);
    }

    [Fact]
    public void AReadOfMoreThanIsThereReturnsWhatIsThere()
    {
        var ring = new AudioRingBuffer(8);
        ring.Write(TestAudio.Ramp(3));

        var output = new float[16];

        Assert.Equal(3, ring.Read(output));
        Assert.Equal(0, ring.Read(output));
    }

    [Fact]
    public void FramesStayContinuousAcrossTheWrapPoint()
    {
        var ring = new AudioRingBuffer(7);
        var written = 0;
        var read = 0;
        var output = new float[10];
        for (var round = 0; round < 200; round++)
        {
            written += ring.Write(TestAudio.Ramp(5, written));
            var frames = ring.Read(output);
            for (var i = 0; i < frames; i++)
            {
                Assert.Equal(read + i, TestAudio.Left(output, i));
                Assert.Equal(-(read + i), TestAudio.Right(output, i));
            }

            read += frames;
        }

        Assert.Equal(written, read);
    }

    [Fact]
    public void SkipDiscardsTheOldestFrames()
    {
        var ring = new AudioRingBuffer(16);
        ring.Write(TestAudio.Ramp(10));

        Assert.Equal(4, ring.Skip(4));
        var output = new float[2];
        ring.Read(output);

        Assert.Equal(4, TestAudio.Left(output, 0));
        Assert.Equal(5, ring.Skip(100));
    }

    [Fact]
    public void WritesAndReadsDoNotAllocate()
    {
        var ring = new AudioRingBuffer(1024);
        var input = TestAudio.Ramp(300);
        var output = new float[600];
        var times = new long[300];

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 50; i++)
            {
                ring.Write(input, i);
                ring.SkipOlderThan(i);
                ring.Read(output, times);
            }
        });

        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task AWriterAndAReaderOnDifferentThreadsSeeAnUnbrokenSequence()
    {
        const int Frames = 1_000_000;
        var ring = new AudioRingBuffer(500);
        var cancellation = TestContext.Current.CancellationToken;

        var writer = Task.Run(
            () =>
            {
                var next = 0;
                var block = new float[2 * 97];
                while (next < Frames)
                {
                    var count = Math.Min(97, Frames - next);
                    for (var i = 0; i < count; i++)
                    {
                        block[2 * i] = next + i;
                        block[(2 * i) + 1] = -(next + i);
                    }

                    next += ring.Write(block.AsSpan(0, 2 * count));
                }
            },
            cancellation);

        var expected = 0;
        var output = new float[2 * 61];
        while (expected < Frames)
        {
            cancellation.ThrowIfCancellationRequested();
            var frames = ring.Read(output);
            for (var i = 0; i < frames; i++)
            {
                Assert.Equal(expected, TestAudio.Left(output, i));
                Assert.Equal(-expected, TestAudio.Right(output, i));
                expected++;
            }
        }

        await writer;
    }
}
