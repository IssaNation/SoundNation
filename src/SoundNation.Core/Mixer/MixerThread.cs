using System.Collections.Concurrent;

namespace SoundNation.Core.Mixer;

/// <summary>
/// The thread that sees and changes the volume of other programs. Everything about their sessions happens on it, so nobody else
/// ever waits for Windows or for the disk, and the callbacks of Windows only leave a note.
/// </summary>
/// <remarks>The methods can be called on any thread. <see cref="Stop"/> has to be called for the volumes to go back.</remarks>
public sealed class MixerThread : ISessionSink, IDisposable
{
    /// <summary>The time between two readings of the meters.</summary>
    public static readonly TimeSpan MeterInterval = TimeSpan.FromSeconds(1.0 / 15);

    private readonly BlockingCollection<Action> _work = [];
    private readonly Thread _thread;
    private readonly Func<IJournalFile> _openJournal;
    private readonly Func<ISessionSink, ISessionSource> _openSessions;
    private readonly Action<string> _log;
    private readonly TimeProvider _time;
    private readonly MixerWish _first;
    private SessionMixer? _mixer;
    private Action<MixerMeters>? _meters;
    private TimeSpan _nextMeters;
    private volatile bool _isStopping;

    /// <param name="journalPath">The file of the journal.</param>
    /// <param name="openSessions">Makes what finds the sessions. Called on the thread.</param>
    /// <param name="wish">What the user wants at the start.</param>
    /// <param name="log">Records an event, without the names of programs and devices.</param>
    public MixerThread(string journalPath, Func<ISessionSink, ISessionSource> openSessions, MixerWish wish, Action<string> log)
        : this(() => new JournalFile(journalPath), openSessions, wish, log, TimeProvider.System)
    {
    }

    internal MixerThread(
        Func<IJournalFile> openJournal, Func<ISessionSink, ISessionSource> openSessions, MixerWish wish, Action<string> log, TimeProvider time)
    {
        _openJournal = openJournal;
        _openSessions = openSessions;
        _first = wish;
        _log = log;
        _time = time;

        // A thread of .NET is in the multithreaded apartment unless it is told otherwise, which is what the sessions need.
        _thread = new(Run) { IsBackground = true, Name = "Mixer" };
    }

    /// <summary>Raised on the mixer's thread when something has changed. The first one comes once all sessions are known.</summary>
    public event Action<MixerSnapshot>? Changed;

    /// <summary>Starts it.</summary>
    public void Start() => _thread.Start();

    /// <summary>Takes a new wish of the user.</summary>
    /// <param name="wish">The wish.</param>
    public void SetWish(MixerWish wish) => Post(() => _mixer!.SetWish(wish));

    /// <summary>
    /// Puts everything back at once.
    /// </summary>
    /// <param name="wish">What the user wants from now on. It should change nothing.</param>
    /// <returns>Whether nothing of SoundNation is left.</returns>
    public Task<bool> RestoreAsync(MixerWish wish)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryPost(() =>
        {
            try
            {
                var isDone = _mixer!.Restore(wish);

                // Whoever waits sees at once what is left.
                _mixer.IsChanged = false;
                Changed?.Invoke(_mixer.CreateSnapshot());
                done.SetResult(isDone);
            }
            catch (Exception exception)
            {
                done.TrySetResult(false);
                Report(exception);
            }
        }))
        {
            done.SetResult(false);
        }

        return done.Task;
    }

    /// <summary>
    /// Asks for the meters, or ends that.
    /// </summary>
    /// <param name="receive">Called on the mixer's thread, or <see langword="null"/>.</param>
    public void WatchMeters(Action<MixerMeters>? receive) => Post(() => _meters = receive);

    /// <summary>
    /// Puts everything back and ends the thread. Waits for it, but not longer than the limit.
    /// </summary>
    /// <param name="limit">How long to wait.</param>
    /// <returns>Whether it is done.</returns>
    public bool Stop(TimeSpan limit)
    {
        _isStopping = true;
        TryPost(() => { });
        return !_thread.IsAlive || _thread.Join(limit);
    }

    /// <inheritdoc/>
    public void Dispose() => Stop(TimeSpan.FromSeconds(5));

    /// <inheritdoc/>
    public void Post(Action action) => TryPost(action);

    /// <inheritdoc/>
    void ISessionSink.Appeared(IAppSession session) => _mixer!.Appeared(session);

    /// <inheritdoc/>
    void ISessionSink.Touched(IAppSession session) => _mixer!.Touched(session);

    /// <inheritdoc/>
    void ISessionSink.ActivityChanged(IAppSession session) => _mixer!.IsChanged = true;

    /// <inheritdoc/>
    void ISessionSink.Ended(IAppSession session) => _mixer!.Ended(session);

    /// <inheritdoc/>
    void ISessionSink.SetAccess(bool hasAccess) => _mixer!.SetAccess(hasAccess);

    private bool TryPost(Action action)
    {
        try
        {
            _work.Add(action);
            return true;
        }
        catch (InvalidOperationException)
        {
            // It has ended.
            return false;
        }
    }

    private void Run()
    {
        using var mixer = _mixer = new(new(_openJournal(), IsGone), _first, _time);
        ISessionSource? sessions = null;
        try
        {
            Try(() =>
            {
                sessions = _openSessions(this);
                sessions.Start();
            });
            while (!_isStopping)
            {
                TimeSpan? next = null;
                Try(() => next = mixer.Run());
                if (mixer.IsChanged)
                {
                    mixer.IsChanged = false;
                    Try(() => Changed?.Invoke(mixer.CreateSnapshot()));
                }

                if (_work.TryTake(out var action, ToMilliseconds(NextTime(next))))
                {
                    // All that has come together is done together, so that it is one round of writing.
                    do
                    {
                        Try(action);
                    }
                    while (!_isStopping && _work.TryTake(out action));
                }
            }
        }
        finally
        {
            // An app that has started in this moment is put back too.
            _work.CompleteAdding();
            while (_work.TryTake(out var action))
            {
                Try(action);
            }

            Try(mixer.Quit);
            Try(() => sessions?.Dispose());
        }
    }

    // Hands out the meters if it is time, and says when to go on.
    private TimeSpan? NextTime(TimeSpan? next)
    {
        if (_meters is not { } receive)
        {
            return next;
        }

        var now = _time.GetElapsedTime(0);
        if (now >= _nextMeters)
        {
            _nextMeters = now + MeterInterval;
            Try(() => receive(_mixer!.ReadMeters()));
        }

        var wait = _nextMeters - now;
        return next < wait ? next : wait;
    }

    private static int ToMilliseconds(TimeSpan? wait) =>
        wait is { } time ? (int)Math.Clamp(Math.Ceiling(time.TotalMilliseconds), 0, int.MaxValue) : Timeout.Infinite;

    // One thing that goes wrong must not end the app, which would leave everything as it is.
    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Report(exception);
        }
    }

    private void Report(Exception exception) => _log($"The mixer had an error: {exception.GetType().Name} 0x{exception.HResult:X8}.");

    // A drive that is not connected, or a folder that cannot be looked into, says nothing about the program.
    private static bool IsGone(string program)
    {
        try
        {
            _ = File.GetAttributes(program);
            return false;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return Directory.Exists(Path.GetPathRoot(program));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
