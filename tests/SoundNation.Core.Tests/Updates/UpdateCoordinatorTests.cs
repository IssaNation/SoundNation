using SoundNation.Core.Settings;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

public sealed class UpdateCoordinatorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FirstCheck = Start.AddSeconds(60);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly TestClock _clock = new(Start);
    private readonly RecordingUpdateLog _log = new();

    [Fact]
    public async Task OffMakesNoRequestAndStops()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Off);

        await Coordinator(service, store).RunAsync(_cancellationToken);

        Assert.Equal(0, service.CheckCalls);
        Assert.Equal(0, store.Saves);
        Assert.Contains("INFO Update checks are off.", _log.Lines);
    }

    [Fact]
    public async Task NotifyChecksSixtySecondsAfterStartAndDoesNotDownload()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Notify);
        var coordinator = Coordinator(service, store);
        var found = new List<AvailableUpdate>();
        coordinator.UpdateFound += (_, update) => found.Add(update);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = coordinator.RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, service.CheckCalls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => _log.Contains("Update available: 0.0.1 -> 0.0.2"));

        Assert.Equal(1, service.CheckCalls);
        Assert.Equal([new AvailableUpdate("0.0.2", IsDowngrade: false)], found);
        Assert.Equal(new AvailableUpdate("0.0.2", false), coordinator.AvailableUpdate);
        Assert.Empty(service.Downloads);
        Assert.Equal(FirstCheck, store.Current.Updates.LastCheckUtc);
        AssertNeverInstalled(service);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.False(_log.HasFailures);
    }

    [Fact]
    public async Task AutomaticDownloadsButInstallsOnlyWhenAsked()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var coordinator = Coordinator(service, Store(UpdateMode.Automatic));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = coordinator.RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await WaitUntilAsync(() => _log.Contains("Downloaded 0.0.2; it is installed when SoundNation quits."));

        Assert.Equal([new AvailableUpdate("0.0.2", false)], service.Downloads);
        Assert.Equal(new AvailableUpdate("0.0.2", false), service.PendingUpdate);

        // A day in the background must not install it either: only quitting or the next start does.
        await WaitForCheckTimerAsync(FirstCheck.AddHours(24));
        _clock.Advance(FirstCheck.AddHours(24) - _clock.GetUtcNow());
        await WaitUntilAsync(() => service.CheckCalls == 2);
        AssertNeverInstalled(service);
        Assert.Single(service.Downloads);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task ACheckDuringTheLastDayWaitsForTheRestOfIt()
    {
        // Another run of the program checked 23 hours ago.
        var service = new FakeUpdateService();
        var coordinator = Coordinator(service, Store(UpdateMode.Notify, lastCheckUtc: Start.AddHours(-23)));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = coordinator.RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(Start.AddHours(1));
        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(0, service.CheckCalls);

        _clock.Advance(TimeSpan.FromMinutes(59));
        await WaitUntilAsync(() => service.CheckCalls == 1);
        Assert.Contains("INFO No update: 0.0.1 is current (test feed, Stable).", _log.Lines);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task AFailedCheckIsLoggedAndTriedAgainOnlyAfterADay()
    {
        var service = new FakeUpdateService { OnCheck = _ => throw new HttpRequestException("No connection.") };
        var store = Store(UpdateMode.Automatic);
        var coordinator = Coordinator(service, store);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = coordinator.RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await WaitUntilAsync(() => _log.Contains("ERROR Update check failed (test feed, Stable). | HttpRequestException"));

        Assert.Equal(FirstCheck, store.Current.Updates.LastCheckUtc);
        await WaitForCheckTimerAsync(FirstCheck.AddHours(24));
        _clock.Advance(FirstCheck.AddHours(24) - _clock.GetUtcNow() - TimeSpan.FromSeconds(1));
        Assert.Equal(1, service.CheckCalls);
        Assert.False(run.IsCompleted);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => service.CheckCalls == 2);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task TimeAsleepCountsTowardsTheNextCheck()
    {
        // The last check was an hour ago, so the next one is due 23 hours from now by the wall clock.
        // Timers do not run while the PC sleeps, so one 23-hour wait would end only after 23 hours awake.
        var service = new FakeUpdateService();
        var due = Start.AddHours(23);
        var coordinator = Coordinator(service, Store(UpdateMode.Notify, lastCheckUtc: Start.AddHours(-1)));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = coordinator.RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(Start.Add(UpdateCoordinator.LongestWait));
        _clock.Sleep(TimeSpan.FromHours(16));
        _clock.Advance(TimeSpan.FromHours(1));

        // 17 hours have passed by the wall clock; 6 more hours awake reach the due time.
        await WaitForCheckTimerAsync(due);
        Assert.Equal(0, service.CheckCalls);
        _clock.Advance(due - _clock.GetUtcNow());
        await WaitUntilAsync(() => service.CheckCalls == 1);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task ACheckThatHangsIsAbandonedAfterTwoMinutes()
    {
        // The check ignores its cancellation token, so only the coordinator's own timeout can end it.
        var hung = new TaskCompletionSource<AvailableUpdate?>();
        var service = new FakeUpdateService { OnCheck = _ => hung.Task };
        var coordinator = Coordinator(service, Store(UpdateMode.Automatic));

        var check = coordinator.CheckOnceAsync(new UpdateSettings { Mode = UpdateMode.Automatic }, _cancellationToken);
        _clock.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(0.1));
        Assert.False(check.IsCompleted);

        _clock.Advance(TimeSpan.FromSeconds(0.1));
        await check.WaitAsync(TimeSpan.FromSeconds(10), _cancellationToken);

        Assert.Equal(TimeSpan.FromMinutes(2), UpdateCoordinator.CheckTimeout);
        Assert.Contains("ERROR Update check failed (test feed, Stable). | TimeoutException", _log.Lines);
        Assert.Empty(service.Downloads);
    }

    [Fact]
    public async Task ASlowCheckOfManyRequestsIsNotCutOff()
    {
        // On a slow link the release list and ten feed files, one after another, take far longer than
        // the 10 seconds each request may take on its own.
        var answer = new TaskCompletionSource<AvailableUpdate?>();
        var service = new FakeUpdateService { OnCheck = _ => answer.Task };
        var coordinator = Coordinator(service, Store(UpdateMode.Notify));

        var check = coordinator.CheckOnceAsync(new UpdateSettings(), _cancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(60));
        answer.SetResult(new AvailableUpdate("0.0.2", IsDowngrade: false));
        await check.WaitAsync(TimeSpan.FromSeconds(10), _cancellationToken);

        Assert.Contains("INFO Update available: 0.0.1 -> 0.0.2 (test feed, Stable).", _log.Lines);
        Assert.False(_log.HasFailures);
    }

    [Fact]
    public async Task ACheckThatHonoursCancellationIsCancelledAtTheTimeout()
    {
        var service = new FakeUpdateService
        {
            OnCheck = async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            },
        };
        var coordinator = Coordinator(service, Store(UpdateMode.Notify));

        var check = coordinator.CheckOnceAsync(new UpdateSettings(), _cancellationToken);
        _clock.Advance(UpdateCoordinator.CheckTimeout);
        await check.WaitAsync(TimeSpan.FromSeconds(10), _cancellationToken);

        Assert.True(_log.Contains("ERROR Update check failed (test feed, Stable)."));
    }

    [Fact]
    public async Task AnUpdateAlreadyDownloadedIsNotDownloadedAgain()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) }.WithUpdate("0.0.2");
        var coordinator = Coordinator(service, Store(UpdateMode.Automatic));

        await coordinator.CheckOnceAsync(new UpdateSettings { Mode = UpdateMode.Automatic }, _cancellationToken);

        Assert.Empty(service.Downloads);
        Assert.Contains("INFO Update 0.0.2 is already downloaded.", _log.Lines);
    }

    [Fact]
    public async Task ANewerReleaseThanThePendingOneIsDownloaded()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) }.WithUpdate("0.0.3");
        var coordinator = Coordinator(service, Store(UpdateMode.Automatic));

        await coordinator.CheckOnceAsync(new UpdateSettings { Mode = UpdateMode.Automatic }, _cancellationToken);

        Assert.Equal([new AvailableUpdate("0.0.3", false)], service.Downloads);
        Assert.Equal("0.0.3", service.PendingUpdate?.Version);
    }

    [Fact]
    public async Task AFailedDownloadIsLogged()
    {
        var service = new FakeUpdateService { OnDownload = (_, _) => throw new IOException("Disk full.") }.WithUpdate("0.0.2");
        var coordinator = Coordinator(service, Store(UpdateMode.Automatic));

        await coordinator.CheckOnceAsync(new UpdateSettings { Mode = UpdateMode.Automatic }, _cancellationToken);

        Assert.Contains("ERROR Download of 0.0.2 failed. | IOException", _log.Lines);
        Assert.Null(service.PendingUpdate);
    }

    [Fact]
    public async Task ARollbackIsReportedAsOne()
    {
        var service = new FakeUpdateService("0.0.3").WithUpdate("0.0.1", isDowngrade: true);
        var coordinator = Coordinator(service, Store(UpdateMode.Automatic));

        await coordinator.CheckOnceAsync(new UpdateSettings { Mode = UpdateMode.Automatic }, _cancellationToken);

        Assert.Contains("INFO Rollback available: 0.0.3 -> 0.0.1 (test feed, Stable).", _log.Lines);
        Assert.Equal("0.0.1", service.PendingUpdate?.Version);
    }

    [Theory]
    [InlineData("0.2.0", null, UpdateChannel.Stable)]
    [InlineData("0.2.0-beta.1", null, UpdateChannel.Beta)]
    [InlineData("0.2.0", UpdateChannel.Beta, UpdateChannel.Beta)]
    [InlineData("0.2.0-beta.1", UpdateChannel.Stable, UpdateChannel.Stable)]
    public async Task TheCheckUsesTheChosenChannelOrTheBuildsOwn(string version, UpdateChannel? chosen, UpdateChannel expected)
    {
        var service = new FakeUpdateService(version);
        var coordinator = Coordinator(service, Store(UpdateMode.Notify));

        await coordinator.CheckOnceAsync(new UpdateSettings { Channel = chosen }, _cancellationToken);

        Assert.Equal([expected], service.CheckedChannels);
    }

    [Fact]
    public async Task TurningUpdatesOffWhileWaitingPreventsTheCheck()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Notify);
        var coordinator = Coordinator(service, store);

        var run = coordinator.RunAsync(_cancellationToken);
        await _clock.WaitForTimerAsync(FirstCheck);
        store.Current = store.Current with { Updates = store.Current.Updates with { Mode = UpdateMode.Off } };
        _clock.Advance(TimeSpan.FromSeconds(60));
        await run.WaitAsync(TimeSpan.FromSeconds(10), _cancellationToken);

        Assert.Equal(0, service.CheckCalls);
    }

    [Fact]
    public async Task UnreadableSettingsAreLoggedAndTriedAgainAnHourLater()
    {
        var service = new FakeUpdateService();
        var store = Store(UpdateMode.Notify);
        store.LoadFailure = new IOException("Locked.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = Coordinator(service, store).RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(Start.Add(UpdateCoordinator.LongestWait));
        Assert.Contains("ERROR The update settings could not be read or saved; trying again in an hour. | IOException", _log.Lines);
        Assert.False(run.IsCompleted);

        store.LoadFailure = null;
        _clock.Advance(UpdateCoordinator.LongestWait);
        await WaitUntilAsync(() => service.CheckCalls == 1);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task SettingsThatCannotBeSavedDoNotStopTheChecks()
    {
        // For example, another program holds settings.json open while the time of the check is saved.
        var service = new FakeUpdateService();
        var store = Store(UpdateMode.Notify);
        store.SaveFailure = new IOException("The file is in use.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var run = Coordinator(service, store).RunAsync(stop.Token);
        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await _clock.WaitForTimerAsync(FirstCheck.Add(UpdateCoordinator.LongestWait));
        Assert.Contains("ERROR The update settings could not be read or saved; trying again in an hour. | IOException", _log.Lines);
        Assert.Equal(0, service.CheckCalls);

        store.SaveFailure = null;
        _clock.Advance(UpdateCoordinator.LongestWait);
        await WaitUntilAsync(() => service.CheckCalls == 1);
        Assert.Equal(FirstCheck.Add(UpdateCoordinator.LongestWait), store.Current.Updates.LastCheckUtc);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task QuittingInstallsThePendingUpdateWithoutRestarting()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) };
        var coordinator = Coordinator(service, Store(UpdateMode.Notify));

        Assert.True(await coordinator.ApplyPendingUpdateOnExitAsync(sessionEnding: false));

        Assert.Equal(1, service.ApplyOnExitCalls);
        Assert.Empty(service.ApplyThenStartCalls);
        Assert.Contains("INFO Installing update 0.0.1 -> 0.0.2 after exit.", _log.Lines);
    }

    [Fact]
    public async Task QuittingWithNothingPendingDoesNothing()
    {
        var service = new FakeUpdateService();

        Assert.False(await Coordinator(service, Store(UpdateMode.Automatic)).ApplyPendingUpdateOnExitAsync(sessionEnding: false));
        Assert.Equal(0, service.ApplyOnExitCalls);
    }

    [Fact]
    public async Task QuittingWithUpdatesOffDoesNotInstall()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) };

        Assert.False(await Coordinator(service, Store(UpdateMode.Off)).ApplyPendingUpdateOnExitAsync(sessionEnding: false));
        Assert.Equal(0, service.ApplyOnExitCalls);
    }

    [Fact]
    public async Task AWindowsShutdownLeavesTheUpdateForTheNextStart()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) };

        Assert.False(await Coordinator(service, Store(UpdateMode.Automatic)).ApplyPendingUpdateOnExitAsync(sessionEnding: true));
        Assert.Equal(0, service.ApplyOnExitCalls);
        Assert.True(_log.Contains("installed at the next start"));
    }

    [Fact]
    public async Task AnInstallerThatFailsToStartIsLoggedNotThrown()
    {
        var service = new FakeUpdateService
        {
            PendingUpdate = new AvailableUpdate("0.0.2", false),
            ApplyFailure = new InvalidOperationException("Update.exe is missing."),
        };

        Assert.False(await Coordinator(service, Store(UpdateMode.Automatic)).ApplyPendingUpdateOnExitAsync(sessionEnding: false));
        Assert.Contains("ERROR The update could not be installed on exit. | InvalidOperationException", _log.Lines);
    }

    [Fact]
    public async Task AnUpdateLeftFromAnEarlierRunIsInstalledAtStartupAndThenStarted()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) };
        string[] arguments = ["--minimized"];

        Assert.True(await Coordinator(service, Store(UpdateMode.Notify)).ApplyPendingUpdateAtStartupAsync(arguments, startedByUpdater: false));

        Assert.Equal([arguments], service.ApplyThenStartCalls);
        Assert.Equal(0, service.ApplyOnExitCalls);
    }

    [Fact]
    public async Task AnUpdateStillPendingAfterTheInstallerRanIsNotRetried()
    {
        // Without this the program would hand over to the installer at every start, for ever.
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) };

        Assert.False(await Coordinator(service, Store(UpdateMode.Notify)).ApplyPendingUpdateAtStartupAsync([], startedByUpdater: true));

        Assert.Empty(service.ApplyThenStartCalls);
        Assert.True(_log.HasFailures);
    }

    [Fact]
    public async Task StartupWithNothingPendingOrUpdatesOffStartsNormally()
    {
        var nothingPending = new FakeUpdateService();
        Assert.False(await Coordinator(nothingPending, Store(UpdateMode.Automatic)).ApplyPendingUpdateAtStartupAsync([], startedByUpdater: false));

        var off = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.0.2", false) };
        Assert.False(await Coordinator(off, Store(UpdateMode.Off)).ApplyPendingUpdateAtStartupAsync([], startedByUpdater: false));

        Assert.Empty(nothingPending.ApplyThenStartCalls);
        Assert.Empty(off.ApplyThenStartCalls);
    }

    private static InMemorySettingsStore Store(UpdateMode mode, DateTimeOffset? lastCheckUtc = null) =>
        new(new AppSettings { Updates = new UpdateSettings { Mode = mode, LastCheckUtc = lastCheckUtc } });

    private static void AssertNeverInstalled(FakeUpdateService service)
    {
        Assert.Equal(0, service.ApplyOnExitCalls);
        Assert.Empty(service.ApplyThenStartCalls);
    }

    // The scheduler waits at most an hour at a time. Steps the clock through those waits until the
    // scheduler is waiting for 'due' itself.
    private async Task WaitForCheckTimerAsync(DateTimeOffset due)
    {
        while (due - _clock.GetUtcNow() > UpdateCoordinator.LongestWait)
        {
            await _clock.WaitForTimerAsync(_clock.GetUtcNow() + UpdateCoordinator.LongestWait);
            _clock.Advance(UpdateCoordinator.LongestWait);
        }

        await _clock.WaitForTimerAsync(due);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true within 10 seconds.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private UpdateCoordinator Coordinator(FakeUpdateService service, InMemorySettingsStore store) =>
        new(service, store, _clock, _log);
}
