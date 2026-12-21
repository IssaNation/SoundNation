namespace SoundNation.Audio.Realtime;

/// <summary>
/// The lowest and highest of a series of values, written by one audio thread and read by any
/// thread without locks. A reader can ask for a fresh window; the writer starts it at its next value.
/// </summary>
internal sealed class WindowedRange
{
    private double _min = double.NaN;
    private double _max = double.NaN;
    private int _resetRequests;
    private int _resetsDone;

    /// <summary>
    /// Gets the lowest value in the current window, or NaN before the first value.
    /// </summary>
    public double Min => Volatile.Read(ref _min);

    /// <summary>
    /// Gets the highest value in the current window, or NaN before the first value.
    /// </summary>
    public double Max => Volatile.Read(ref _max);

    /// <summary>
    /// Adds a value. Writer thread only.
    /// </summary>
    public void Add(double value)
    {
        var requests = Volatile.Read(ref _resetRequests);
        if (requests != _resetsDone)
        {
            _resetsDone = requests;
            Volatile.Write(ref _min, value);
            Volatile.Write(ref _max, value);
            return;
        }

        // NaN compares false, so the first value replaces it.
        if (!(value >= _min))
        {
            Volatile.Write(ref _min, value);
        }

        if (!(value <= _max))
        {
            Volatile.Write(ref _max, value);
        }
    }

    /// <summary>
    /// Asks the writer to start a new window. Any thread.
    /// </summary>
    public void RequestReset() => Interlocked.Increment(ref _resetRequests);
}
