using SoundNation.App.Updates;
using SoundNation.Core.Updates;

namespace SoundNation.App.Tests.Updates;

// Real Velopack code against a folder feed and a fake install (TestVelopackLocator). No test here may
// leave a package pending and then call ApplyOnExit: that would start an installer.
public sealed class VelopackUpdateServiceTests : IDisposable
{
    private readonly TestFeed _feed = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _feed.Dispose();

    [Fact]
    public async Task ANewerReleaseInTheFeedIsFound()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");

        var update = await Service("0.0.1").CheckAsync(_cancellationToken);

        Assert.Equal(new AvailableUpdate("0.0.2", IsDowngrade: false), update);
    }

    [Fact]
    public async Task TheNewestReleaseFindsNothing()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");

        Assert.Null(await Service("0.0.2").CheckAsync(_cancellationToken));
    }

    [Fact]
    public async Task WhenTheRunningReleaseWasWithdrawnTheNewestRemainingOneIsOffered()
    {
        // 0.0.3 was taken out of the feed: installs of it are offered 0.0.2.
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");

        var update = await Service("0.0.3").CheckAsync(_cancellationToken);

        Assert.Equal(new AvailableUpdate("0.0.2", IsDowngrade: true), update);
    }

    [Fact]
    public async Task AFeedOfAnotherAppIsNotOfferedAsARollback()
    {
        // SoundNation 0.2.0 pointed at a test build's feed: its 0.0.2 would otherwise be a "rollback".
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");
        var service = new VelopackUpdateService("0.2.0", new UpdateFeed(UpdateFeedKind.Folder, _feed.FeedDirectory), _feed.Install("0.2.0", appId: "IssaNation.SoundNation"));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CheckAsync(_cancellationToken));

        Assert.Equal(
            $"The feed's release 0.0.2 is a package of another app ({TestFeed.PackageId}), not of this one (IssaNation.SoundNation); it is ignored.",
            failure.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadAsync(new AvailableUpdate("0.0.2", IsDowngrade: true), progress: null, _cancellationToken));
        Assert.Null(service.PendingUpdate);
    }

    [Fact]
    public async Task ANewerPackageOfAnotherAppInTheFeedIsNotOffered()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2").WithRelease("0.0.3", packageId: "IssaNation.SomethingElse");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service("0.0.1").CheckAsync(_cancellationToken));
    }

    [Fact]
    public async Task ADownloadedUpdateIsVerifiedAndPending()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");
        var service = Service("0.0.1");
        var progress = new RecordingProgress();
        Assert.Null(service.PendingUpdate);

        var update = await service.CheckAsync(_cancellationToken);
        await service.DownloadAsync(update!, progress, _cancellationToken);

        Assert.Equal(new AvailableUpdate("0.0.2", false), service.PendingUpdate);
        Assert.True(File.Exists(Path.Combine(_feed.PackagesDirectory, $"{TestFeed.PackageId}-0.0.2-full.nupkg")));
        Assert.Equal(100, progress.Values[^1]);
    }

    [Fact]
    public async Task ADownloadedPackageThatIsDeletedIsNotPendingAnyMore()
    {
        // Older than the running version, so only this run knows that it was downloaded.
        _feed.WithRelease("0.0.1");
        var service = Service("0.0.2");
        await service.DownloadAsync((await service.CheckAsync(_cancellationToken))!, progress: null, _cancellationToken);
        Assert.Equal(new AvailableUpdate("0.0.1", IsDowngrade: true), service.PendingUpdate);

        File.Delete(Path.Combine(_feed.PackagesDirectory, $"{TestFeed.PackageId}-0.0.1-full.nupkg"));

        Assert.Null(service.PendingUpdate);
        Assert.False(service.ApplyOnExit());
    }

    [Fact]
    public async Task AnUpdateDownloadedInAnEarlierSessionIsPendingAtTheNextStart()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");
        var firstSession = Service("0.0.1");
        await firstSession.DownloadAsync((await firstSession.CheckAsync(_cancellationToken))!, progress: null, _cancellationToken);

        var nextSession = Service("0.0.1");

        Assert.Equal(new AvailableUpdate("0.0.2", false), nextSession.PendingUpdate);

        nextSession.DiscardPending();

        Assert.Null(nextSession.PendingUpdate);
        Assert.Null(Service("0.0.1").PendingUpdate);
        nextSession.DiscardPending();
    }

    [Fact]
    public async Task APackageThatDoesNotMatchItsChecksumIsRejected()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2", wrongChecksum: true);
        var service = Service("0.0.1");
        var update = await service.CheckAsync(_cancellationToken);

        await Assert.ThrowsAnyAsync<Exception>(() => service.DownloadAsync(update!, progress: null, _cancellationToken));

        Assert.Null(service.PendingUpdate);
        Assert.Empty(Directory.EnumerateFiles(_feed.PackagesDirectory, "*.nupkg"));
    }

    [Fact]
    public async Task DownloadingAReleaseTheLastCheckDidNotFindIsRefused()
    {
        _feed.WithRelease("0.0.1").WithRelease("0.0.2");
        var service = Service("0.0.1");

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadAsync(new AvailableUpdate("0.0.2", false), progress: null, _cancellationToken));

        await service.CheckAsync(_cancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadAsync(new AvailableUpdate("0.0.9", false), progress: null, _cancellationToken));
    }

    [Fact]
    public void WithNothingDownloadedNoInstallerIsStarted()
    {
        _feed.WithRelease("0.0.1");
        var service = Service("0.0.1");

        Assert.Null(service.PendingUpdate);
        Assert.False(service.ApplyOnExit());
        Assert.False(service.ApplyOnExitThenStart(["--minimized"]));
    }

    [Theory]
    [InlineData("0.2.0", UpdateChannel.Stable)]
    [InlineData("0.2.0-beta.1", UpdateChannel.Beta)]
    public void TheChannelStartsAsTheRunningBuildsOwn(string version, UpdateChannel expected)
    {
        Assert.Equal(expected, new VelopackUpdateService(version, UpdateFeed.GitHub).Channel);
    }

    [Fact]
    public void TheSourceIsDescribedForTheLog()
    {
        Assert.Equal($"test folder {_feed.FeedDirectory}", Service("0.0.1").SourceDescription);
        Assert.Equal(UpdateFeed.RepositoryUrl, new VelopackUpdateService("0.0.1", UpdateFeed.GitHub).SourceDescription);
    }

    private VelopackUpdateService Service(string installedVersion) =>
        new(installedVersion, new UpdateFeed(UpdateFeedKind.Folder, _feed.FeedDirectory), _feed.Install(installedVersion));
}
