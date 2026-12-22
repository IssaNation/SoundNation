namespace SoundNation.Audio;

/// <summary>
/// Raises the engine's events, one at a time and in order, on a pool thread: never on an audio thread and
/// never on the thread that made the call.
/// </summary>
internal sealed class EventPump
{
    // How soon the end of a sound is noticed.
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    private readonly Func<bool> _poll;
    private readonly Action<EndpointStatus> _onStatus;
    private readonly Action<EngineEvent> _onEvent;
    private readonly AsyncSignal _signal;
    private readonly Lock _gate = new();
    private readonly Queue<(EndpointStatus? Status, EngineEvent Event)> _pending = [];
    private bool _completed;

    /// <param name="poll">Posts what the audio threads have to report. Returns whether to ask again soon.</param>
    /// <param name="onStatus">Raises a status change.</param>
    /// <param name="onEvent">Raises an engine event.</param>
    /// <param name="time">The clock.</param>
    public EventPump(Func<bool> poll, Action<EndpointStatus> onStatus, Action<EngineEvent> onEvent, TimeProvider time)
    {
        _poll = poll;
        _onStatus = onStatus;
        _onEvent = onEvent;
        _signal = new AsyncSignal(time);
        _ = Task.Run(RunAsync);
    }

    /// <summary>Gets a value indicating whether everything posted has been raised.</summary>
    public bool IsIdle => _signal.IsWaiting();

    public void Post(in EndpointStatus status) => Post((status, default));

    public void Post(in EngineEvent engineEvent) => Post((null, engineEvent));

    /// <summary>Asks the audio threads' side for news now, and keeps asking while there may be more.</summary>
    public void Wake() => _signal.Set();

    /// <summary>Raises what is left, then ends.</summary>
    public void Complete()
    {
        Volatile.Write(ref _completed, true);
        _signal.Set();
    }

    private void Post((EndpointStatus? Status, EngineEvent Event) item)
    {
        lock (_gate)
        {
            _pending.Enqueue(item);
        }

        _signal.Set();
    }

    private async Task RunAsync()
    {
        while (true)
        {
            var completed = Volatile.Read(ref _completed);
            var pollAgain = _poll();
            while (TryTake(out var item))
            {
                try
                {
                    if (item.Status is { } status)
                    {
                        _onStatus(status);
                    }
                    else
                    {
                        _onEvent(item.Event);
                    }
                }
                catch (Exception)
                {
                    // A handler's fault is its own. The events after this one must still arrive.
                }
            }

            if (completed)
            {
                return;
            }

            await _signal.WaitAsync(pollAgain ? PollInterval : null).ConfigureAwait(false);
        }
    }

    private bool TryTake(out (EndpointStatus? Status, EngineEvent Event) item)
    {
        lock (_gate)
        {
            return _pending.TryDequeue(out item);
        }
    }
}
