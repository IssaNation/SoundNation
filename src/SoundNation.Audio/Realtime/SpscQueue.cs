using System.Numerics;

namespace SoundNation.Audio.Realtime;

/// <summary>
/// A bounded, lock-free queue for exactly one producer thread and one consumer thread. Neither
/// side allocates, blocks or spins: a full queue refuses the item, an empty one returns nothing.
/// </summary>
/// <remarks>
/// The engine uses it to pass commands from the control side (which serializes its callers, so it
/// is one producer) to one audio thread (the one consumer).
/// </remarks>
/// <typeparam name="T">The item type; a struct keeps enqueueing allocation-free.</typeparam>
internal sealed class SpscQueue<T>
{
    private readonly T[] _items;
    private readonly int _mask;

    // Each counter only ever grows, and only its own side writes it: the producer owns _tail and
    // the consumer owns _head. Volatile writes publish an item only after it has been stored, and
    // volatile reads see the other side's progress.
    private long _head;
    private long _tail;

    public SpscQueue(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        var size = (int)BitOperations.RoundUpToPowerOf2((uint)capacity);
        _items = new T[size];
        _mask = size - 1;
    }

    public int Capacity => _items.Length;

    /// <summary>
    /// Gets the number of queued items. Exact only when called from one of the two sides while the
    /// other is idle; otherwise a snapshot.
    /// </summary>
    public int Count => (int)(Volatile.Read(ref _tail) - Volatile.Read(ref _head));

    /// <summary>
    /// Adds an item. Producer thread only.
    /// </summary>
    /// <returns><see langword="false"/> when the queue is full; the item is not added.</returns>
    public bool TryEnqueue(in T item)
    {
        var tail = _tail;
        if (tail - Volatile.Read(ref _head) >= _items.Length)
        {
            return false;
        }

        _items[tail & _mask] = item;
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }

    /// <summary>
    /// Removes the oldest item. Consumer thread only.
    /// </summary>
    /// <returns><see langword="false"/> when the queue is empty.</returns>
    public bool TryDequeue(out T item)
    {
        var head = _head;
        if (head == Volatile.Read(ref _tail))
        {
            item = default!;
            return false;
        }

        var slot = head & _mask;
        item = _items[slot];

        // Drop the queue's own reference, so a clip in a finished command can be collected.
        _items[slot] = default!;
        Volatile.Write(ref _head, head + 1);
        return true;
    }
}
