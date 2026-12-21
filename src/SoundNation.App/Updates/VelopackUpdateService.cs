using SoundNation.Core.Updates;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace SoundNation.App.Updates;

/// <summary>
/// <see cref="IUpdateService"/> on Velopack. Only for copies in an installer layout, after
/// <see cref="UpdaterHook.Run"/> has run.
/// </summary>
/// <remarks>
/// Downgrades are allowed: when the running release is no longer in the feed (it was withdrawn), or
/// the user moved from the beta to the stable channel, the newest release in the feed is offered
/// even though it is older. That is how a bad release is rolled back without a server.
/// </remarks>
internal sealed class VelopackUpdateService : IUpdateService
{
    private readonly UpdateFeed _feed;
    private readonly IVelopackLocator? _locator;
    private readonly Lock _gate = new();
    private UpdateInfo? _lastFound;
    private VelopackAsset? _downloaded;
    private volatile UpdateChannel _channel;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="currentVersion">The running version, for logs.</param>
    /// <param name="feed">Where updates come from.</param>
    /// <param name="locator">Velopack's view of the install; <see langword="null"/> for the real one (tests pass a fake).</param>
    public VelopackUpdateService(string currentVersion, UpdateFeed feed, IVelopackLocator? locator = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        ArgumentNullException.ThrowIfNull(feed);

        CurrentVersion = currentVersion;
        _feed = feed;
        _locator = locator;
        _channel = UpdateSettings.ChannelOf(currentVersion);
    }

    /// <inheritdoc/>
    public string CurrentVersion { get; }

    /// <inheritdoc/>
    public UpdateChannel Channel
    {
        get => _channel;
        set => _channel = value;
    }

    /// <inheritdoc/>
    public string SourceDescription => _feed.Description;

    /// <inheritdoc/>
    public AvailableUpdate? PendingUpdate
    {
        get
        {
            var manager = CreateManager();
            var asset = PendingAsset(manager);
            return asset is null ? null : ToAvailableUpdate(asset, manager);
        }
    }

    /// <inheritdoc/>
    public async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        var manager = CreateManager();

        // Velopack's check takes no token; the short request timeout (ShortTimeoutFileDownloader)
        // ends the underlying requests, and WaitAsync returns as soon as the caller gives up.
        var found = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _lastFound = found;
        }

        return found is null ? null : ToAvailableUpdate(found.TargetFullRelease, manager);
    }

    /// <inheritdoc/>
    public async Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);

        UpdateInfo? found;
        lock (_gate)
        {
            found = _lastFound;
        }

        if (found is null || found.TargetFullRelease.Version.ToString() != update.Version)
        {
            throw new InvalidOperationException($"Version {update.Version} was not found by the last check; check again first.");
        }

        Action<int>? report = progress is null ? null : progress.Report;
        await CreateManager().DownloadUpdatesAsync(found, report, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _downloaded = found.TargetFullRelease;
        }
    }

    /// <inheritdoc/>
    public bool ApplyOnExit() => Apply(start: false, arguments: null);

    /// <inheritdoc/>
    public bool ApplyOnExitThenStart(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return Apply(start: true, arguments);
    }

    private static AvailableUpdate ToAvailableUpdate(VelopackAsset asset, UpdateManager manager) =>
        new(asset.Version.ToString(), manager.CurrentVersion is { } current && asset.Version < current);

    private bool Apply(bool start, IReadOnlyList<string>? arguments)
    {
        var manager = CreateManager();
        var asset = PendingAsset(manager);
        if (asset is null)
        {
            return false;
        }

        // Update.exe waits for this process to exit, then installs with no window (--silent) and,
        // unless asked, does not start the program (--norestart).
        manager.WaitExitThenApplyUpdates(asset, silent: true, restart: start, restartArgs: arguments?.ToArray());
        return true;
    }

    private VelopackAsset? PendingAsset(UpdateManager manager)
    {
        lock (_gate)
        {
            if (_downloaded is not null)
            {
                return _downloaded;
            }
        }

        // A newer package downloaded in an earlier session. (A downloaded downgrade is only known in
        // memory: Velopack reports only newer packages as pending.)
        return manager.UpdatePendingRestart;
    }

    private UpdateManager CreateManager()
    {
        IUpdateSource source = _feed.Kind switch
        {
            // Beta also searches pre-releases; the newest release of either kind wins.
            UpdateFeedKind.GitHubReleases => new GithubSource(_feed.Location, accessToken: null, prerelease: _channel == UpdateChannel.Beta, new ShortTimeoutFileDownloader()),
            UpdateFeedKind.Web => new SimpleWebSource(_feed.Location, new ShortTimeoutFileDownloader()),
            _ => new SimpleFileSource(new DirectoryInfo(_feed.Location)),
        };

        return new UpdateManager(source, new UpdateOptions { AllowVersionDowngrade = true }, _locator);
    }
}
