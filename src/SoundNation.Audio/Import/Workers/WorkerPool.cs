using SoundNation.Core.Workers;

namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// The processes that decode files of one kind. One is started when it is needed, used again for the next files, and
/// ended when it has had nothing to do for a while.
/// </summary>
/// <remarks>
/// All members can be called from any thread. There are never more processes at work than callers.
/// </remarks>
public sealed class WorkerPool : IDisposable
{
    /// <summary>How long a process without work is kept.</summary>
    internal static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(10);

    /// <summary>How long a process may take to start: far longer than on any PC on which it does.</summary>
    internal static readonly TimeSpan StartTime = TimeSpan.FromSeconds(30);

    /// <summary>How long no process is started after none would start. A whole library may be waiting to be read.</summary>
    internal static readonly TimeSpan PauseTime = TimeSpan.FromSeconds(10);

    /// <summary>How long closing waits for a process that is just being started: Windows takes some milliseconds.</summary>
    internal static readonly TimeSpan CloseTime = TimeSpan.FromSeconds(5);

    private readonly Func<bool, IWorkerProcess> _start;
    private readonly Action<string> _log;
    private readonly TimeProvider _clock;

    // Guards the lists, and is not held while a process is started, used or waited for.
    private readonly Lock _gate = new();
    private readonly HashSet<Worker> _all = [];
    private readonly List<Worker> _idle = [];
    private int _starting;
    private long? _failedToStart;
    private bool _disposed;

    private volatile bool _canRead;

    /// <summary>
    /// Creates the pool. It starts nothing yet.
    /// </summary>
    /// <param name="start">Starts a process that runs <see cref="DecodeWorker"/>: one that can read next to nothing if
    /// given <see langword="true"/>, else one that can read what the user can, but still change nothing.</param>
    /// <param name="log">Called with a line for each notable event.</param>
    /// <param name="clock">The clock; the system's unless given.</param>
    public WorkerPool(Func<bool, IWorkerProcess> start, Action<string>? log = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        _start = start;
        _log = log ?? (_ => { });
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>
    /// Ends all processes and waits until they are gone, which takes a moment. Work under way ends as cancelled.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _idle.Clear();
        }

        // Those that are being started right now are not in the list yet, and no more will be.
        var began = _clock.GetTimestamp();
        SpinWait.SpinUntil(() => Volatile.Read(ref _starting) == 0 || _clock.GetElapsedTime(began) >= CloseTime);
        List<Worker> workers;
        lock (_gate)
        {
            workers = [.. _all];
        }

        // All at once first, so that they end side by side.
        workers.ForEach(worker => worker.Kill());
        workers.ForEach(worker => worker.Dispose());
    }

    /// <summary>
    /// Has a process do something. If the process fails, a new one tries once more.
    /// </summary>
    /// <param name="work">Sends the request and reads the answer. Called twice at most, on this thread.</param>
    /// <param name="cancellationToken">Ends the process, and so the work.</param>
    /// <returns>What <paramref name="work"/> returned.</returns>
    /// <exception cref="WorkerFailedException">Both processes failed.</exception>
    /// <exception cref="IOException">No process could be started.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled, or the pool is closed.</exception>
    internal T Run<T>(Func<Worker, T> work, CancellationToken cancellationToken)
    {
        for (var isRetry = false; ; isRetry = true)
        {
            var worker = Take(startNew: isRetry, cancellationToken);
            try
            {
                using (KillWhenCancelled(worker, cancellationToken))
                {
                    return work(worker);
                }
            }
            catch (WorkerFailedException exception)
            {
                ThrowIfCancelled(cancellationToken);
                _log($"The process that decodes files {exception.Message}.");
                if (isRetry)
                {
                    throw;
                }
            }
            finally
            {
                GiveBack(worker);
            }
        }
    }

    private static CancellationTokenRegistration KillWhenCancelled(Worker worker, CancellationToken cancellationToken) =>
        cancellationToken.UnsafeRegister(static worker => ((Worker)worker!).Kill(), worker);

    private static string Describe(Exception exception) =>
        exception is WorkerFailedException ? $"it {exception.Message}" : $"{exception.GetType().Name} 0x{exception.HResult:X8}";

    private Worker Take(bool startNew, CancellationToken cancellationToken)
    {
        ThrowIfCancelled(cancellationToken);
        bool isKnown;
        lock (_gate)
        {
            if (!startNew && _idle.Count > 0)
            {
                var idle = _idle[^1];
                _idle.RemoveAt(_idle.Count - 1);
                idle.IdleTimer?.Dispose();
                return idle;
            }

            isKnown = _failedToStart is not null;
            if (_failedToStart is { } failed && _clock.GetElapsedTime(failed) < PauseTime)
            {
                throw new IOException("The process that decodes files could not be started a moment ago.");
            }
        }

        try
        {
            var worker = StartWithFewestRights(cancellationToken);
            lock (_gate)
            {
                _failedToStart = null;
            }

            return worker;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            lock (_gate)
            {
                _failedToStart = _clock.GetTimestamp();
            }

            // One line until it works again is enough.
            if (!isKnown)
            {
                _log($"The process that decodes files could not be started: {Describe(exception)}.");
            }

            throw new IOException("The process that decodes files could not be started.", exception);
        }
    }

    // Security software or a policy can keep a process that can read next to nothing from starting. One that can read
    // still changes nothing. No file can bring this about: the process has not been given one yet.
    private Worker StartWithFewestRights(CancellationToken cancellationToken)
    {
        if (_canRead)
        {
            return Start(readsNothing: false, cancellationToken);
        }

        try
        {
            return Start(readsNothing: true, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var worker = Start(readsNothing: false, cancellationToken);
            _canRead = true;
            _log($"The process that decodes files only starts if it can read the files of the user: {Describe(exception)}.");
            return worker;
        }
    }

    private Worker Start(bool readsNothing, CancellationToken cancellationToken)
    {
        var worker = StartProcess(readsNothing, cancellationToken);
        try
        {
            // The pool can have been closed while the process was started. From here on, closing it finds the process.
            ThrowIfCancelled(cancellationToken);

            // Whichever comes first counts, being ready or the time: the timer can still fire after it was disposed.
            var isDecided = 0;
            using var limit = _clock.CreateTimer(
                _ =>
                {
                    if (Interlocked.Exchange(ref isDecided, 1) == 0)
                    {
                        worker.Kill();
                    }
                },
                null,
                StartTime,
                Timeout.InfiniteTimeSpan);
            using (KillWhenCancelled(worker, cancellationToken))
            {
                worker.WaitUntilReady();
            }

            return Interlocked.Exchange(ref isDecided, 1) == 0 ? worker : throw new WorkerFailedException("took too long to start");
        }
        catch (Exception)
        {
            GiveBack(worker);
            ThrowIfCancelled(cancellationToken);
            throw;
        }
    }

    private Worker StartProcess(bool readsNothing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            // Looked at together with the count, so that closing either prevents the start or waits for it.
            if (_disposed)
            {
                throw Closed();
            }

            _starting++;
        }

        try
        {
            var worker = new Worker(_start(readsNothing));
            lock (_gate)
            {
                _all.Add(worker);
            }

            return worker;
        }
        finally
        {
            lock (_gate)
            {
                _starting--;
            }
        }
    }

    // Keeps the process for the next file, or ends it when it is not known to be waiting for one.
    private void GiveBack(Worker worker)
    {
        lock (_gate)
        {
            if (worker.IsReady && !_disposed)
            {
                _idle.Add(worker);
                var time = ++worker.IdleTimes;
                worker.IdleTimer = _clock.CreateTimer(_ => EndIdle(worker, time), null, IdleTime, Timeout.InfiniteTimeSpan);
                return;
            }
        }

        End(worker);
    }

    private void EndIdle(Worker worker, int time)
    {
        lock (_gate)
        {
            // It can have been taken in this moment, and even be back already.
            if (worker.IdleTimes != time || !_idle.Remove(worker))
            {
                return;
            }
        }

        End(worker);
    }

    // It stays in the list until it is gone, so that closing the pool waits for it.
    private void End(Worker worker)
    {
        worker.Dispose();
        lock (_gate)
        {
            _all.Remove(worker);
        }
    }

    private void ThrowIfCancelled(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed)
            {
                throw Closed();
            }
        }
    }

    private static OperationCanceledException Closed() => new("The processes that decode files are closed.");
}
