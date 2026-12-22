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

    private readonly Func<bool, IWorkerProcess> _start;
    private readonly Action<string> _log;
    private readonly TimeProvider _clock;

    // Guards the lists, and is not held while a process is started, used or waited for.
    private readonly Lock _gate = new();
    private readonly HashSet<Worker> _all = [];
    private readonly List<Worker> _idle = [];
    private bool _disposed;

    private volatile bool _keepsRights;
    private volatile bool _hasFailedToStart;

    /// <summary>
    /// Creates the pool. It starts nothing yet.
    /// </summary>
    /// <param name="start">Starts a process that runs <see cref="DecodeWorker"/>: without the rights of this one if
    /// given <see langword="true"/>, else only with limits.</param>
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
        List<Worker> workers;
        lock (_gate)
        {
            _disposed = true;
            _idle.Clear();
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
        lock (_gate)
        {
            if (!startNew && _idle.Count > 0)
            {
                var idle = _idle[^1];
                _idle.RemoveAt(_idle.Count - 1);
                idle.IdleTimer?.Dispose();
                return idle;
            }
        }

        try
        {
            var worker = StartWithFewestRights(cancellationToken);
            _hasFailedToStart = false;
            return worker;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Every sound of the library can come here, and one line is enough.
            if (!_hasFailedToStart)
            {
                _hasFailedToStart = true;
                _log($"The process that decodes files could not be started: {Describe(exception)}.");
            }

            throw new IOException("The process that decodes files could not be started.", exception);
        }
    }

    // Security software or a policy can keep a process without rights from starting. One with limits only is still far
    // better than decoding here.
    private Worker StartWithFewestRights(CancellationToken cancellationToken)
    {
        if (_keepsRights)
        {
            return Start(withoutRights: false, cancellationToken);
        }

        try
        {
            return Start(withoutRights: true, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var worker = Start(withoutRights: false, cancellationToken);
            _keepsRights = true;
            _log($"The process that decodes files only starts with the rights of the user: {Describe(exception)}.");
            return worker;
        }
    }

    private Worker Start(bool withoutRights, CancellationToken cancellationToken)
    {
        ThrowIfCancelled(cancellationToken);
        var worker = new Worker(_start(withoutRights));
        lock (_gate)
        {
            _all.Add(worker);
        }

        try
        {
            // The pool can have been closed while the process was started. From here on, closing it finds the process.
            ThrowIfCancelled(cancellationToken);
            using var limit = _clock.CreateTimer(_ => worker.Kill(), null, StartTime, Timeout.InfiniteTimeSpan);
            using (KillWhenCancelled(worker, cancellationToken))
            {
                worker.WaitUntilReady();
            }

            return worker;
        }
        catch (Exception)
        {
            GiveBack(worker);
            ThrowIfCancelled(cancellationToken);
            throw;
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
                worker.IdleTimer = _clock.CreateTimer(_ => EndIdle(worker), null, IdleTime, Timeout.InfiniteTimeSpan);
                return;
            }

            _all.Remove(worker);
        }

        worker.Dispose();
    }

    private void EndIdle(Worker worker)
    {
        lock (_gate)
        {
            // It can have been taken in this moment.
            if (!_idle.Remove(worker))
            {
                return;
            }

            _all.Remove(worker);
        }

        worker.Dispose();
    }

    private void ThrowIfCancelled(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed)
            {
                throw new OperationCanceledException("The processes that decode files are closed.");
            }
        }
    }
}
