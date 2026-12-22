using SoundNation.App.Settings;
using SoundNation.Core;
using SoundNation.Core.Paths;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;
using SoundNation.Platform.Windows;

namespace SoundNation.App.Updates;

/// <summary>
/// Wires updates into the program's start and exit. <c>Program.Main</c> calls
/// <see cref="ApplyPendingUpdateAtStartup"/>, then <see cref="Start"/> before the window opens, and
/// <see cref="Stop"/> and <see cref="ApplyOnExit"/> after it has closed.
/// </summary>
internal sealed class Updater : IDisposable
{
    /// <summary>
    /// The name of the updater's log file in <see cref="IAppPaths.LogsDirectory"/>.
    /// </summary>
    public const string LogFileName = "updates.log";

    /// <summary>The longest <see cref="Stop"/> and <see cref="ApplyOnExit"/> take together.</summary>
    internal static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private TimeSpan _timeLeft = StopTimeout;

    private Updater(UpdateCoordinator? coordinator) => Coordinator = coordinator;

    /// <summary>
    /// Gets what checks, downloads and installs, or <see langword="null"/> in a copy that does not update itself.
    /// </summary>
    public UpdateCoordinator? Coordinator { get; }

    /// <summary>
    /// Creates the updater for this start. Copies that cannot update themselves (the portable
    /// zip, a build folder), and test builds with no test feed, get one that does nothing and makes
    /// no network requests.
    /// </summary>
    /// <param name="launch">What <see cref="UpdaterHook.Run"/> found.</param>
    /// <param name="appInfo">The running product and version.</param>
    /// <param name="paths">Where the log goes.</param>
    /// <param name="settings">The settings the app runs with, which hold the update choices.</param>
    /// <param name="store">The store of the same settings, where the time of the last check is saved.</param>
    /// <param name="readVariable">Reads an environment variable; <see langword="null"/> for the real environment (tests pass their own).</param>
    /// <returns>The updater.</returns>
    public static Updater Create(UpdaterLaunch launch, AppInfo appInfo, IAppPaths paths, SettingsService settings, ISettingsStore store, Func<string, string?>? readVariable = null)
    {
        ArgumentNullException.ThrowIfNull(appInfo);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(store);

        var log = new FileUpdateLog(Path.Combine(paths.LogsDirectory, LogFileName), TimeProvider.System);
        if (!launch.CanUpdate)
        {
            log.Info($"{appInfo} started ({launch.Layout}). This copy has no updater; no update checks.");
            return new Updater(coordinator: null);
        }

        // Only a test build reads the test-feed variable, and only here, so a portable copy or
        // SoundNation itself never even looks at it.
        var feed = UpdateFeed.ForProduct(appInfo.ProductName, readVariable ?? Environment.GetEnvironmentVariable);
        if (feed is null)
        {
            log.Info($"{appInfo} started ({launch.Layout}). A test build checks only a test feed, and {UpdateFeed.OverrideVariable} is not set; no update checks.");
            return new Updater(coordinator: null);
        }

        var service = new VelopackUpdateService(appInfo.Version, feed);
        log.Info($"{appInfo} started ({launch.Layout}{(launch.StartedByUpdater ? ", by the installer" : string.Empty)}). Updates from {feed.Description}.");
        var coordinator = new UpdateCoordinator(service, () => settings.Current.Updates, store, TimeProvider.System, log);
        settings.Changed += (_, _) => coordinator.Refresh();
        return new Updater(coordinator);
    }

    /// <summary>
    /// Installs an update left pending by an earlier session, if there is one; see
    /// <see cref="UpdateCoordinator.ApplyPendingUpdateAtStartup"/>. When this returns
    /// <see langword="true"/> the caller must exit without opening a window: the installer starts the
    /// new version once this process has gone.
    /// </summary>
    /// <param name="arguments">The program's arguments, passed on to the new version.</param>
    /// <param name="startedByUpdater">Whether the installer started this process.</param>
    /// <returns><see langword="true"/> when the caller must exit now.</returns>
    public bool ApplyPendingUpdateAtStartup(IReadOnlyList<string> arguments, bool startedByUpdater) =>
        Coordinator is not null && Coordinator.ApplyPendingUpdateAtStartup(arguments, startedByUpdater);

    /// <summary>
    /// Starts the background work. It goes on in every mode, so that the user's choices and requests are
    /// followed at once; the first check by itself is 60 seconds from now at the earliest.
    /// </summary>
    public void Start()
    {
        if (Coordinator is not null)
        {
            _loop ??= Task.Run(() => Coordinator.RunAsync(_stop.Token));
        }
    }

    /// <summary>
    /// Stops the background checks. A download in progress is abandoned.
    /// </summary>
    public void Stop()
    {
        var started = TimeProvider.System.GetTimestamp();
        _stop.Cancel();
        try
        {
            _loop?.Wait(StopTimeout);
        }
        catch (AggregateException)
        {
            // The loop ends by reporting its cancellation.
        }

        _timeLeft = StopTimeout - TimeProvider.System.GetElapsedTime(started);
    }

    /// <summary>
    /// Installs a downloaded update after this process exits, without starting the program again. Call it after
    /// <see cref="Stop"/>. If the two take too long, for example because the disk does not answer, the update is
    /// installed at the next start instead.
    /// </summary>
    public void ApplyOnExit()
    {
        if (Coordinator is not null)
        {
            var isSessionEnding = WindowsSession.IsEnding;
            Task.Run(() => Coordinator.ApplyPendingUpdateOnExit(isSessionEnding)).Wait(_timeLeft > TimeSpan.Zero ? _timeLeft : TimeSpan.Zero);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _stop.Dispose();
}
