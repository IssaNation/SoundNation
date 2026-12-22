using SoundNation.Core.Updates;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace SoundNation.App.Updates;

/// <summary>
/// <see cref="IUpdateService"/> on Velopack. Only for installed copies, after
/// <see cref="UpdaterHook.Run"/> has run.
/// </summary>
/// <remarks>
/// Downgrades are allowed: when the running release is no longer in the feed (it was withdrawn), or
/// the user moved from the beta to the stable channel, the newest release in the feed is offered
/// even though it is older. That is how a bad release is rolled back without a server. A release
/// whose package id is not this app's is never offered: the check fails with a message for the log.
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

        // Velopack's check takes no token; the short limit on each request (ShortTimeoutFileDownloader)
        // ends a request that gets no answer, and WaitAsync returns as soon as the caller gives up.
        var found = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

        // Velopack takes the newest package in the feed whatever its id, and downgrades are allowed,
        // so a feed of another app (a test build's) would otherwise be offered as a rollback.
        if (found is not null && !string.Equals(found.TargetFullRelease.PackageId, manager.AppId, StringComparison.OrdinalIgnoreCase))
        {
            lock (_gate)
            {
                _lastFound = null;
            }

            throw new InvalidOperationException(
                $"The feed's release {found.TargetFullRelease.Version} is a package of another app ({found.TargetFullRelease.PackageId}), not of this one ({manager.AppId}); it is ignored.");
        }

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
    public void DiscardPending()
    {
        if (PendingAsset(CreateManager()) is { } asset && PackagesDirectory is { } folder)
        {
            File.Delete(Path.Combine(folder, asset.FileName));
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

    private string? PackagesDirectory => (_locator ?? VelopackLocator.Current).PackagesDir;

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
                // Only while the package is really there: it can be deleted while the app runs.
                if (PackagesDirectory is { } folder && File.Exists(Path.Combine(folder, _downloaded.FileName)))
                {
                    return _downloaded;
                }

                _downloaded = null;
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
