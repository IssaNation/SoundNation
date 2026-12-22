using SoundNation.Core.Settings;

namespace SoundNation.Core.Updates;

/// <summary>
/// Runs the update policy for as long as the program runs: when to check, what to do with a result in
/// each <see cref="UpdateMode"/>, and whether a downloaded update is installed. Checks and downloads run
/// in the background, one at a time; failures are logged and shown in <see cref="State"/>. Nothing here
/// ever shows a dialog or restarts the program.
/// </summary>
/// <remarks>
/// Without the user's yes (<see cref="UpdateSettings.Mode"/> is <see langword="null"/> or
/// <see cref="UpdateMode.Off"/>) it only does what the user asks for with <see cref="CheckNow"/> and
/// <see cref="Download"/>.
/// </remarks>
public sealed class UpdateCoordinator
{
    /// <summary>
    /// How long one whole update check may take before it is abandoned: 2 minutes. A check is several
    /// requests one after another (the release list, then a feed file from each release), so on a slow
    /// link it takes many seconds. Each request has its own short limit against a server that does
    /// not answer; this one only ends a check that never finishes.
    /// </summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long one download may take before it is abandoned.
    /// </summary>
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The longest the scheduler waits before it looks at the clock again: 1 hour. Timers do not run
    /// while the PC sleeps, so one long wait would put the next check off by every hour of sleep.
    /// It is also how long the scheduler waits after the time of a check could not be saved.
    /// </summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    private readonly IUpdateService _service;
    private readonly Func<UpdateSettings> _choice;
    private readonly ISettingsStore _store;
    private readonly TimeProvider _clock;
    private readonly IUpdateLog _log;
    private readonly UpdateCheckSchedule _schedule;

    // Guards everything below. Held only for short steps: never while a check, a download or a read of
    // the disk runs, because the window calls in from the UI thread.
    private readonly Lock _gate = new();
    private TaskCompletionSource _woken = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private UpdateMode? _mode;
    private UpdateChannel _channel;
    private DateTimeOffset? _lastCheck;
    private DateTimeOffset? _notBefore;
    private bool _checkRequested;
    private AvailableUpdate? _found;

    // Whether the download of what was found has ended, and how. It is not tried again by itself before the next check,
    // also when its package is gone or cannot be installed: one yes is one download.
    private bool _downloadEnded;
    private bool _downloadFailed;

    // The version the user asked for with Download. Without it, only Automatic downloads.
    private string? _askedVersion;
    private AvailableUpdate? _pending;

    // A downloaded release that the last check did not offer any more.
    private string? _withdrawnVersion;

    // Where the pending release was found, when it was downloaded in this run.
    private UpdateChannel? _pendingChannel;
    private Operation? _running;
    private Action? _stopRunning;
    private UpdateProgress _lastCheckResult;
    private int _downloadPercent;
    private volatile UpdateState _state = new();

    /// <summary>
    /// Creates the coordinator.
    /// </summary>
    /// <param name="service">Finds, downloads and installs updates.</param>
    /// <param name="choice">Gets the user's update choices as they are now, on any thread. Call <see cref="Refresh"/> after they change.</param>
    /// <param name="store">Where the time of the last check is saved.</param>
    /// <param name="clock">The clock for the schedule and the timeouts.</param>
    /// <param name="log">Where events and failures are recorded.</param>
    /// <param name="schedule">When to check; <see langword="null"/> for 60 seconds after start, then every 24 hours.</param>
    public UpdateCoordinator(IUpdateService service, Func<UpdateSettings> choice, ISettingsStore store, TimeProvider clock, IUpdateLog log, UpdateCheckSchedule? schedule = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(log);

        _service = service;
        _choice = choice;
        _store = store;
        _clock = clock;
        _log = log;
        _schedule = schedule ?? new UpdateCheckSchedule(clock);

        var settings = choice();
        _mode = settings.Mode;
        _channel = settings.EffectiveChannel(service.CurrentVersion);
        _lastCheck = settings.LastCheckUtc;
        _state = new UpdateState { LastCheckUtc = _lastCheck };
    }

    private enum Operation
    {
        Check,
        Download,
    }

    /// <summary>
    /// Raised, on a background thread, after <see cref="State"/> has changed.
    /// </summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Gets what the updater is doing and what it has found. It can be read on any thread.
    /// </summary>
    public UpdateState State => _state;

    /// <summary>
    /// Gets the running version, for example "0.2.0".
    /// </summary>
    public string CurrentVersion => _service.CurrentVersion;

    /// <summary>
    /// Asks for a check now, in every mode. Returns at once; <see cref="State"/> tells how it goes.
    /// </summary>
    public void CheckNow()
    {
        lock (_gate)
        {
            _checkRequested = true;
            Wake();
        }
    }

    /// <summary>
    /// Asks to download <see cref="UpdateState.Available"/>, in every mode; it is then installed when
    /// the program quits. Returns at once; <see cref="State"/> tells how it goes.
    /// </summary>
    public void Download()
    {
        lock (_gate)
        {
            if (_found is not null)
            {
                _askedVersion = _found.Version;
                ForgetDownload();
                Wake();
            }
        }
    }

    /// <summary>
    /// Looks at the user's choices again. What runs is stopped, and what was found is forgotten, when it
    /// does not fit them any more. Call it on any thread after the choices changed; it returns at once.
    /// </summary>
    public void Refresh()
    {
        lock (_gate)
        {
            FollowChoice();
            Wake();
        }
    }

    /// <summary>
    /// Does the checks and downloads that are due or asked for, until cancelled. Never throws, except to
    /// report cancellation. Call it once.
    /// </summary>
    /// <param name="cancellationToken">Stops the loop when the program exits.</param>
    /// <returns>A task that ends when the loop stops.</returns>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var saidOff = false;
        while (true)
        {
            Task woken;
            lock (_gate)
            {
                // Taken before anything is looked at, so no change after this point is missed.
                woken = _woken.Task;
            }

            TimeSpan wait;
            try
            {
                ReadPending();
                Operation? next;
                bool isOff;
                lock (_gate)
                {
                    FollowChoice();
                    isOff = !ChecksByItself;
                    (next, wait) = Next();
                }

                Publish();
                if (isOff && !saidOff)
                {
                    _log.Info("Update checks are off.");
                }

                saidOff = isOff;
                if (next is { } operation)
                {
                    await (operation == Operation.Check ? CheckAsync(cancellationToken) : DownloadAsync(cancellationToken)).ConfigureAwait(false);
                    continue;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // The wait means that a failure which stays cannot spin.
                _log.Failure("The updater failed; trying again in an hour.", exception);
                wait = LongestWait;
            }

            await woken.WaitAsync(wait, _clock, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Installs the downloaded update, if any, after this process exits; the program is not started
    /// again. Call it once the window has closed and <see cref="RunAsync"/> has stopped. Does nothing
    /// when the update does not fit the user's choices, or when Windows is shutting down (installing
    /// could be cut off halfway).
    /// </summary>
    /// <param name="sessionEnding"><see langword="true"/> when Windows is shutting down or signing the user out.</param>
    /// <returns><see langword="true"/> when the installer was started.</returns>
    public bool ApplyPendingUpdateOnExit(bool sessionEnding)
    {
        try
        {
            if (ReadPending() is not { } pending)
            {
                return false;
            }

            if (!IsPendingWanted())
            {
                _log.Info($"Update {pending.Version} is downloaded but not installed, because it does not fit the update settings.");
                return false;
            }

            if (sessionEnding)
            {
                _log.Info($"Windows is ending the session, so update {pending.Version} is not installed now.");
                return false;
            }

            if (_service.ApplyOnExit())
            {
                _log.Info($"Installing update {_service.CurrentVersion} -> {pending.Version} after exit.");
                return true;
            }

            return false;
        }
        catch (Exception exception)
        {
            _log.Failure("The update could not be installed on exit.", exception);
            return false;
        }
    }

    /// <summary>
    /// At startup, before any window opens: when an update was downloaded in an earlier session that
    /// ended without installing it (the program was killed, or Windows shut down), installs it and has
    /// the installer start the new version with the same arguments. The caller must then exit at once.
    /// </summary>
    /// <param name="arguments">The program's command-line arguments, passed on to the new version.</param>
    /// <param name="startedByUpdater">
    /// <see langword="true"/> when the installer itself started this process after installing. An update
    /// that is still pending then failed to install, and is not retried now, so a failure cannot loop.
    /// </param>
    /// <returns><see langword="true"/> when the installer was started and the caller must exit.</returns>
    public bool ApplyPendingUpdateAtStartup(IReadOnlyList<string> arguments, bool startedByUpdater)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        try
        {
            if (ReadPending() is not { } pending)
            {
                return false;
            }

            if (startedByUpdater)
            {
                _log.Failure($"Update {pending.Version} is still pending after the installer ran; it is not retried now.");
                return false;
            }

            if (IsPendingWanted() && _service.ApplyOnExitThenStart(arguments))
            {
                _log.Info($"Installing update {_service.CurrentVersion} -> {pending.Version}, downloaded earlier, before starting.");
                return true;
            }

            return false;
        }
        catch (Exception exception)
        {
            _log.Failure("The pending update could not be installed at startup.", exception);
            return false;
        }
    }

    // The members from here to Publish need the gate.
    private bool ChecksByItself => _mode is UpdateMode.Notify or UpdateMode.Automatic;

    // The pending release, when the choices allow to install it. Turning updates off, or going to
    // the stable channel, also holds back what was downloaded before, unless the user asked for it since.
    private AvailableUpdate? Ready =>
        _pending is { } pending
        && pending.Version != _withdrawnVersion
        && (ChecksByItself || pending.Version == _askedVersion)
        && (_channel == UpdateChannel.Beta || UpdateSettings.ChannelOf(pending.Version) == UpdateChannel.Stable)
        && !(pending.IsDowngrade && _pendingChannel != _channel)
            ? pending
            : null;

    private AvailableUpdate? Available => _found is { } found && found.Version != Ready?.Version ? found : null;

    private bool IsDownloadWanted => Available is { } available && !_downloadEnded && (_mode == UpdateMode.Automatic || available.Version == _askedVersion);

    private void Wake()
    {
        _woken.TrySetResult();
        _woken = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void ForgetDownload() => _downloadEnded = _downloadFailed = false;

    private void FollowChoice()
    {
        var settings = _choice();
        var channel = settings.EffectiveChannel(_service.CurrentVersion);
        if (settings.Mode != _mode)
        {
            _mode = settings.Mode;
            ForgetDownload();
            if (!ChecksByItself)
            {
                // Off means that everything stops, also what the user asked for before.
                _checkRequested = false;
                _askedVersion = null;
            }
        }

        if (channel != _channel)
        {
            _channel = channel;
            _found = null;
            _withdrawnVersion = null;
            _lastCheckResult = UpdateProgress.None;
            _askedVersion = null;
            _checkRequested |= ChecksByItself;
            _stopRunning?.Invoke();
        }

        var isStillWanted = _running switch
        {
            Operation.Check => ChecksByItself || _checkRequested,
            Operation.Download => IsDownloadWanted,
            _ => true,
        };
        if (!isStillWanted)
        {
            _stopRunning?.Invoke();
        }
    }

    private (Operation? Operation, TimeSpan Wait) Next()
    {
        if (IsDownloadWanted)
        {
            return (Operation.Download, TimeSpan.Zero);
        }

        if (_checkRequested)
        {
            return (Operation.Check, TimeSpan.Zero);
        }

        if (!ChecksByItself)
        {
            return (null, Timeout.InfiniteTimeSpan);
        }

        var wait = _schedule.DelayUntilNextCheck(_lastCheck);
        if (_notBefore - _clock.GetUtcNow() is { } more && more > wait)
        {
            wait = more;
        }

        // The time left is worked out again from the wall clock after each wait, so time spent asleep counts.
        return wait <= TimeSpan.Zero ? (Operation.Check, TimeSpan.Zero) : (null, wait < LongestWait ? wait : LongestWait);
    }

    private void Publish()
    {
        lock (_gate)
        {
            var available = Available;
            var state = new UpdateState
            {
                Check = _running == Operation.Check ? UpdateProgress.Running : _lastCheckResult,
                LastCheckUtc = _lastCheck,
                Available = available,
                Download = available is null ? UpdateProgress.None
                    : _running == Operation.Download ? UpdateProgress.Running
                    : _downloadFailed ? UpdateProgress.Failed
                    : UpdateProgress.None,
                DownloadPercent = _running == Operation.Download ? _downloadPercent : 0,
                Ready = Ready,
            };
            if (state == _state)
            {
                return;
            }

            _state = state;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // Reads the disk, so not under the gate.
    private AvailableUpdate? ReadPending()
    {
        var pending = _service.PendingUpdate;
        lock (_gate)
        {
            _pending = pending;
        }

        return pending;
    }

    private bool IsPendingWanted()
    {
        lock (_gate)
        {
            FollowChoice();
            return Ready is not null;
        }
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        // The attempt is saved first: a check that fails (offline, rate-limited) waits for the next
        // interval like any other, instead of being retried in a loop.
        var now = _clock.GetUtcNow();
        try
        {
            await _store.UpdateAsync(
                current => current with { Updates = current.Updates with { LastCheckUtc = now } },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // For example, another program has the file open. A check the user asked for still runs.
            _log.Failure("The time of the update check could not be saved.", exception);
            lock (_gate)
            {
                _notBefore = now + LongestWait;
                if (!_checkRequested)
                {
                    return;
                }
            }
        }

        UpdateChannel channel;
        CancellationToken stop;
        lock (_gate)
        {
            // Saving can have found that the settings file is unreadable. The settings are then reset,
            // and with them the permission to check.
            FollowChoice();
            if (!ChecksByItself && !_checkRequested)
            {
                return;
            }

            channel = _channel;
            _lastCheck = now;
            stop = Begin(Operation.Check);
        }

        Publish();
        AvailableUpdate? update = null;
        Exception? failure = null;
        try
        {
            _service.Channel = channel;
            update = await RunWithTimeoutAsync(_service.CheckAsync, CheckTimeout, stop, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            failure = exception;
        }

        bool wasStopped;
        lock (_gate)
        {
            FollowChoice();
            wasStopped = End(stop);
            if (wasStopped)
            {
                // Its result is not looked at. The next one uses the new choice.
                _checkRequested |= ChecksByItself;
            }
            else
            {
                _checkRequested = false;
                _lastCheckResult = failure is null ? UpdateProgress.Done : UpdateProgress.Failed;
                if (failure is null)
                {
                    _found = update;
                    ForgetDownload();
                }
            }
        }

        if (!wasStopped && failure is null)
        {
            DropPendingUnless(update);
        }

        if (wasStopped)
        {
            _log.Info("The update check was stopped, because the update settings changed.");
        }
        else if (failure is not null)
        {
            _log.Failure($"Update check failed ({_service.SourceDescription}, {channel}).", failure);
        }
        else if (update is null)
        {
            _log.Info($"No update: {_service.CurrentVersion} is current ({_service.SourceDescription}, {channel}).");
        }
        else
        {
            _log.Info($"{(update.IsDowngrade ? "Rollback" : "Update")} available: {_service.CurrentVersion} -> {update.Version} ({_service.SourceDescription}, {channel}).");
        }
    }

    // A release can be withdrawn after it was downloaded, most likely because it is a bad one. It must not be installed,
    // now or at the next start, which does not check first.
    private void DropPendingUnless(AvailableUpdate? offered)
    {
        var pending = ReadPending();
        var isWithdrawn = pending is not null && pending.Version != offered?.Version;
        lock (_gate)
        {
            _withdrawnVersion = isWithdrawn ? pending!.Version : null;
        }

        if (!isWithdrawn)
        {
            return;
        }

        _log.Info($"Update {pending!.Version} was downloaded, but is not offered any more. It is not installed.");
        try
        {
            _service.DiscardPending();
            ReadPending();
        }
        catch (Exception exception)
        {
            _log.Failure($"The package of {pending.Version} could not be deleted.", exception);
        }
    }

    private async Task DownloadAsync(CancellationToken cancellationToken)
    {
        AvailableUpdate update;
        UpdateChannel channel;
        CancellationToken stop;
        lock (_gate)
        {
            FollowChoice();
            if (!IsDownloadWanted)
            {
                return;
            }

            update = _found!;
            channel = _channel;
            _downloadPercent = 0;
            stop = Begin(Operation.Download);
        }

        Publish();
        Exception? failure = null;
        try
        {
            await RunWithTimeoutAsync(
                async token =>
                {
                    await _service.DownloadAsync(update, new PercentReport(this), token).ConfigureAwait(false);
                    return true;
                },
                DownloadTimeout,
                stop,
                cancellationToken).ConfigureAwait(false);
            if (ReadPending()?.Version != update.Version)
            {
                throw new InvalidOperationException("The downloaded package is not there.");
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            failure = exception;
        }

        bool wasStopped;
        lock (_gate)
        {
            FollowChoice();
            wasStopped = End(stop);
            if (failure is null)
            {
                _pendingChannel = channel;
            }
            else
            {
                _downloadFailed = !wasStopped;
            }

            // One that has succeeded counts as stopped too, because it is not wanted any more.
            _downloadEnded = failure is null || !wasStopped;
        }

        if (failure is null)
        {
            _log.Info($"Downloaded {update.Version}; it is installed when SoundNation quits.");
        }
        else if (wasStopped)
        {
            _log.Info($"The download of {update.Version} was stopped, because the update settings changed.");
        }
        else
        {
            _log.Failure($"Download of {update.Version} failed.", failure);
        }
    }

    private CancellationToken Begin(Operation operation)
    {
        // Not disposed: it has no timer and no links, and a cancellation can still be running its
        // callbacks when the operation has ended. They run on another thread, because the UI thread
        // is one of those that stop an operation.
        var source = new CancellationTokenSource();
        _stopRunning = () => _ = source.CancelAsync();
        _running = operation;
        return source.Token;
    }

    // Returns whether the operation was stopped because it was not wanted any more.
    private bool End(CancellationToken stop)
    {
        _running = null;
        _stopRunning = null;
        return stop.IsCancellationRequested;
    }

    private async Task<T> RunWithTimeoutAsync<T>(Func<CancellationToken, Task<T>> operation, TimeSpan timeout, CancellationToken stop, CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop, timeoutSource.Token);

        // WaitAsync is the backstop for an operation that ignores its token when the time is up or the
        // program exits. 'stop' only goes through the token: the next operation must not start while
        // this one is still using the same files.
        return await operation(linked.Token).WaitAsync(timeout, _clock, cancellationToken).ConfigureAwait(false);
    }

    private sealed class PercentReport(UpdateCoordinator owner) : IProgress<int>
    {
        public void Report(int value)
        {
            lock (owner._gate)
            {
                owner._downloadPercent = Math.Clamp(value, 0, 100);
            }

            owner.Publish();
        }
    }
}
