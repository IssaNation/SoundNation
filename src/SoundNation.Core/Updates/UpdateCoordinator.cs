using SoundNation.Core.Settings;

namespace SoundNation.Core.Updates;

/// <summary>
/// Runs the update policy: when to check, what to do with a result in each <see cref="UpdateMode"/>,
/// and when a downloaded update is installed. All work happens in the background; failures are only
/// logged, and nothing here ever shows a dialog or restarts the program.
/// </summary>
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
    /// It is also how long the scheduler waits after the settings could not be read or saved.
    /// </summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    private readonly IUpdateService _service;
    private readonly ISettingsStore _settings;
    private readonly TimeProvider _clock;
    private readonly IUpdateLog _log;
    private readonly UpdateCheckSchedule _schedule;
    private volatile AvailableUpdate? _availableUpdate;

    /// <summary>
    /// Creates the coordinator.
    /// </summary>
    /// <param name="service">Finds, downloads and installs updates.</param>
    /// <param name="settings">Holds the user's update choices and the time of the last check.</param>
    /// <param name="clock">The clock for the schedule and the timeouts.</param>
    /// <param name="log">Where events and failures are recorded.</param>
    /// <param name="schedule">When to check; <see langword="null"/> for 60 seconds after start, then every 24 hours.</param>
    public UpdateCoordinator(IUpdateService service, ISettingsStore settings, TimeProvider clock, IUpdateLog log, UpdateCheckSchedule? schedule = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(log);

        _service = service;
        _settings = settings;
        _clock = clock;
        _log = log;
        _schedule = schedule ?? new UpdateCheckSchedule(clock);
    }

    /// <summary>
    /// Raised, on a background thread, when a check finds a release to replace the running version.
    /// </summary>
    public event EventHandler<AvailableUpdate>? UpdateFound;

    /// <summary>
    /// Gets the release the last check found, or <see langword="null"/>.
    /// </summary>
    public AvailableUpdate? AvailableUpdate => _availableUpdate;

    /// <summary>
    /// Checks for updates whenever the schedule says one is due, until cancelled or until the mode is
    /// <see cref="UpdateMode.Off"/>. Never throws, except to report cancellation.
    /// </summary>
    /// <param name="cancellationToken">Stops the loop, for example when the program exits.</param>
    /// <returns>A task that completes when the loop stops.</returns>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            try
            {
                var settings = await LoadUpdateSettingsAsync(cancellationToken).ConfigureAwait(false);
                if (settings.Mode == UpdateMode.Off)
                {
                    _log.Info("Update checks are off.");
                    return;
                }

                var delay = _schedule.DelayUntilNextCheck(settings.LastCheckUtc);
                if (delay <= TimeSpan.Zero)
                {
                    await CheckOnceAsync(settings, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // The time left is worked out again from the wall clock after each wait, so time
                // spent asleep counts. The choice may also have changed, or another copy checked.
                wait = delay < LongestWait ? delay : LongestWait;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // The settings could not be read or saved, for example because another program had
                // the file open. Try again later; the wait means this cannot spin.
                _log.Failure("The update settings could not be read or saved; trying again in an hour.", exception);
                wait = LongestWait;
            }

            await Task.Delay(wait, _clock, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Installs the downloaded update, if any, after this process exits; the program is not started
    /// again. Call it once the window has closed. Does nothing when the mode is
    /// <see cref="UpdateMode.Off"/> or Windows is shutting down (installing could be cut off halfway;
    /// the update is installed at the next start instead).
    /// </summary>
    /// <param name="sessionEnding"><see langword="true"/> when Windows is shutting down or signing the user out.</param>
    /// <returns><see langword="true"/> when the installer was started.</returns>
    public async Task<bool> ApplyPendingUpdateOnExitAsync(bool sessionEnding)
    {
        try
        {
            var pending = _service.PendingUpdate;
            if (pending is null)
            {
                return false;
            }

            var settings = await LoadUpdateSettingsAsync(CancellationToken.None).ConfigureAwait(false);
            if (settings.Mode == UpdateMode.Off)
            {
                _log.Info($"Update {pending.Version} is downloaded but not installed, because updates are off.");
                return false;
            }

            if (sessionEnding)
            {
                _log.Info($"Windows is ending the session; update {pending.Version} is installed at the next start.");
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
    public async Task<bool> ApplyPendingUpdateAtStartupAsync(IReadOnlyList<string> arguments, bool startedByUpdater)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        try
        {
            var pending = _service.PendingUpdate;
            if (pending is null)
            {
                return false;
            }

            if (startedByUpdater)
            {
                _log.Failure($"Update {pending.Version} is still pending after the installer ran; it is not retried until the next check.");
                return false;
            }

            var settings = await LoadUpdateSettingsAsync(CancellationToken.None).ConfigureAwait(false);
            if (settings.Mode == UpdateMode.Off)
            {
                return false;
            }

            if (_service.ApplyOnExitThenStart(arguments))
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

    /// <summary>
    /// Runs one check now, records it, and in <see cref="UpdateMode.Automatic"/> downloads what it finds.
    /// </summary>
    /// <param name="settings">The update choices to apply.</param>
    /// <param name="cancellationToken">Cancels the check and the download.</param>
    /// <returns>A task that completes when the check, and any download, is over.</returns>
    internal async Task CheckOnceAsync(UpdateSettings settings, CancellationToken cancellationToken)
    {
        // Record the attempt first: a check that fails (offline, rate-limited) waits for the next
        // interval like any other, instead of being retried in a loop.
        var now = _clock.GetUtcNow();
        await _settings.UpdateAsync(
            current => current with { Updates = current.Updates with { LastCheckUtc = now } },
            cancellationToken).ConfigureAwait(false);

        var channel = settings.EffectiveChannel(_service.CurrentVersion);
        _service.Channel = channel;

        AvailableUpdate? update;
        try
        {
            update = await RunWithTimeoutAsync(_service.CheckAsync, CheckTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _log.Failure($"Update check failed ({_service.SourceDescription}, {channel}).", exception);
            return;
        }

        _availableUpdate = update;
        if (update is null)
        {
            _log.Info($"No update: {_service.CurrentVersion} is current ({_service.SourceDescription}, {channel}).");
            return;
        }

        var kind = update.IsDowngrade ? "Rollback" : "Update";
        _log.Info($"{kind} available: {_service.CurrentVersion} -> {update.Version} ({_service.SourceDescription}, {channel}).");
        UpdateFound?.Invoke(this, update);

        if (settings.Mode != UpdateMode.Automatic)
        {
            return;
        }

        if (_service.PendingUpdate?.Version == update.Version)
        {
            _log.Info($"{kind} {update.Version} is already downloaded.");
            return;
        }

        try
        {
            await RunWithTimeoutAsync(token => _service.DownloadAsync(update, progress: null, token), DownloadTimeout, cancellationToken).ConfigureAwait(false);
            _log.Info($"Downloaded {update.Version}; it is installed when SoundNation quits.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _log.Failure($"Download of {update.Version} failed.", exception);
        }
    }

    private async Task<UpdateSettings> LoadUpdateSettingsAsync(CancellationToken cancellationToken) =>
        (await _settings.LoadAsync(cancellationToken).ConfigureAwait(false)).Updates;

    private async Task<T> RunWithTimeoutAsync<T>(Func<CancellationToken, Task<T>> operation, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        // WaitAsync is the backstop for an operation that ignores its token.
        return await operation(linked.Token).WaitAsync(timeout, _clock, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunWithTimeoutAsync(Func<CancellationToken, Task> operation, TimeSpan timeout, CancellationToken cancellationToken) =>
        await RunWithTimeoutAsync(
            async token =>
            {
                await operation(token).ConfigureAwait(false);
                return true;
            },
            timeout,
            cancellationToken).ConfigureAwait(false);
}
