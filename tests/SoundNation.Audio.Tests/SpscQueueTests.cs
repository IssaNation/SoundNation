using System.Runtime.CompilerServices;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Tests;

public sealed class SpscQueueTests
{
    [Fact]
    public void ItemsComeOutInTheOrderTheyWentIn()
    {
        var queue = new SpscQueue<int>(8);

        for (var i = 0; i < 5; i++)
        {
            Assert.True(queue.TryEnqueue(i));
        }

        for (var i = 0; i < 5; i++)
        {
            Assert.True(queue.TryDequeue(out var item));
            Assert.Equal(i, item);
        }

        Assert.False(queue.TryDequeue(out _));
    }

    [Fact]
    public void CapacityIsRoundedUpToAPowerOfTwo()
    {
        Assert.Equal(8, new SpscQueue<int>(5).Capacity);
        Assert.Equal(256, new SpscQueue<int>(256).Capacity);
    }

    [Fact]
    public void AFullQueueRefusesItemsWithoutLosingAny()
    {
        var queue = new SpscQueue<int>(4);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(queue.TryEnqueue(i));
        }

        Assert.False(queue.TryEnqueue(99));
        Assert.Equal(4, queue.Count);

        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal(0, first);
        Assert.True(queue.TryEnqueue(4));
        Assert.Equal([1, 2, 3, 4], Drain(queue));
    }

    [Fact]
    public void ItWrapsAroundManyTimes()
    {
        var queue = new SpscQueue<int>(4);
        var next = 0;
        var expected = 0;
        for (var round = 0; round < 1000; round++)
        {
            Assert.True(queue.TryEnqueue(next++));
            Assert.True(queue.TryEnqueue(next++));
            Assert.True(queue.TryDequeue(out var a));
            Assert.True(queue.TryDequeue(out var b));
            Assert.Equal(expected++, a);
            Assert.Equal(expected++, b);
        }
    }

    [Fact]
    public void DequeuingReleasesTheReferenceItHeld()
    {
        var queue = new SpscQueue<object?>(2);
        var weak = EnqueueUnreachableObject(queue);

        Assert.True(DequeueAndForget(queue));
        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.False(weak.IsAlive);
    }

    [Fact]
    public void EnqueueAndDequeueOfStructsDoNotAllocate()
    {
        var queue = new SpscQueue<(long, double)>(16);

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                queue.TryEnqueue((i, i));
                queue.TryDequeue(out _);
            }
        });

        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task OneProducerAndOneConsumerOnDifferentThreadsKeepEveryItemInOrder()
    {
        const int Count = 2_000_000;
        var queue = new SpscQueue<long>(64);
        var cancellation = TestContext.Current.CancellationToken;

        var producer = Task.Run(
            () =>
            {
                for (long i = 0; i < Count;)
                {
                    if (queue.TryEnqueue(i))
                    {
                        i++;
                    }
                    else
                    {
                        Thread.SpinWait(1);
                    }
                }
            },
            cancellation);

        long expected = 0;
        while (expected < Count)
        {
            cancellation.ThrowIfCancellationRequested();
            if (queue.TryDequeue(out var item))
            {
                Assert.Equal(expected, item);
                expected++;
            }
        }

        await producer;
        Assert.False(queue.TryDequeue(out _));
    }

    // Not inlined, so no local of the test method keeps the item alive in a Debug build.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool DequeueAndForget(SpscQueue<object?> queue) => queue.TryDequeue(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference EnqueueUnreachableObject(SpscQueue<object?> queue)
    {
        var item = new object();
        queue.TryEnqueue(item);
        return new WeakReference(item);
    }

    private static List<int> Drain(SpscQueue<int> queue)
    {
        var items = new List<int>();
        while (queue.TryDequeue(out var item))
        {
            items.Add(item);
        }

        return items;
    }
}
