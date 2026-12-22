using System.Collections.Concurrent;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

public sealed class UpdateCoordinatorTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FirstCheck = Start.AddSeconds(60);
    private static readonly AvailableUpdate Newer = new("0.0.2", IsDowngrade: false);

    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly TestClock _clock = new(Start);
    private readonly RecordingUpdateLog _log = new();
    private Task? _run;

    public async ValueTask DisposeAsync()
    {
        // The loop ends only by being stopped, whatever happened in the test.
        if (_run is not null)
        {
            Assert.False(_run.IsCompleted);
            await _stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _run.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        _stop.Dispose();
    }

    [Theory]
    [InlineData(UpdateMode.Off)]
    [InlineData(null)]
    public async Task NothingIsCheckedWithoutTheUsersYes(UpdateMode? mode)
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(mode);

        Run(service, store);
        await WaitUntilAsync(() => _log.Contains("INFO Update checks are off."));
        _clock.Advance(TimeSpan.FromDays(3));
        await SettleAsync();

        Assert.Equal(0, service.CheckCalls);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task NotifyChecksSixtySecondsAfterStartAndDoesNotDownload()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Notify);
        var coordinator = Run(service, store);

        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, service.CheckCalls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => coordinator.State.Available is not null);

        Assert.Equal(new UpdateState { Check = UpdateProgress.Done, LastCheckUtc = FirstCheck, Available = Newer }, coordinator.State);
        Assert.Equal(1, service.CheckCalls);
        Assert.Equal(FirstCheck, store.Current.Updates.LastCheckUtc);
        Assert.Contains("INFO Update available: 0.0.1 -> 0.0.2 (test feed, Stable).", _log.Lines);
        Assert.False(_log.HasFailures);
        Assert.Empty(service.Downloads);
        AssertNeverInstalled(service);
    }

    [Fact]
    public async Task AutomaticDownloadsButInstallsOnlyWhenAsked()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await WaitUntilAsync(() => coordinator.State.Ready is not null);

        Assert.Equal(new UpdateState { Check = UpdateProgress.Done, LastCheckUtc = FirstCheck, Ready = Newer }, coordinator.State);
        Assert.Equal([Newer], service.Downloads);

        // A day in the background must not install it either, or download it again.
        await WaitForCheckTimerAsync(FirstCheck.AddHours(24));
        _clock.Advance(FirstCheck.AddHours(24) - _clock.GetUtcNow());
        await WaitUntilAsync(() => coordinator.State.LastCheckUtc == FirstCheck.AddHours(24) && coordinator.State.Check == UpdateProgress.Done);
        Assert.Equal(2, service.CheckCalls);
        AssertNeverInstalled(service);
        Assert.Single(service.Downloads);
    }

    [Fact]
    public async Task ACheckDuringTheLastDayWaitsForTheRestOfIt()
    {
        // Another run of the program checked 23 hours ago.
        var service = new FakeUpdateService();
        Run(service, Store(UpdateMode.Notify, lastCheckUtc: Start.AddHours(-23)));

        await _clock.WaitForTimerAsync(Start.AddHours(1));
        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(0, service.CheckCalls);

        _clock.Advance(TimeSpan.FromMinutes(59));
        await WaitUntilAsync(() => _log.Contains("INFO No update: 0.0.1 is current (test feed, Stable)."));
        Assert.Equal(1, service.CheckCalls);
    }

    [Fact]
    public async Task AFailedCheckIsLoggedAndTriedAgainOnlyAfterADay()
    {
        var service = new FakeUpdateService { OnCheck = _ => throw new HttpRequestException("No connection.") };
        var store = Store(UpdateMode.Automatic);
        var coordinator = Run(service, store);

        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Failed);

        Assert.True(_log.Contains("ERROR Update check failed (test feed, Stable). | HttpRequestException"));
        Assert.Equal(FirstCheck, store.Current.Updates.LastCheckUtc);
        await WaitForCheckTimerAsync(FirstCheck.AddHours(24));
        _clock.Advance(FirstCheck.AddHours(24) - _clock.GetUtcNow() - TimeSpan.FromSeconds(1));
        Assert.Equal(1, service.CheckCalls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => service.CheckCalls == 2);
    }

    [Fact]
    public async Task TimeAsleepCountsTowardsTheNextCheck()
    {
        // The last check was an hour ago, so the next one is due 23 hours from now by the wall clock.
        // Timers do not run while the PC sleeps, so one 23-hour wait would end only after 23 hours awake.
        var service = new FakeUpdateService();
        var due = Start.AddHours(23);
        Run(service, Store(UpdateMode.Notify, lastCheckUtc: Start.AddHours(-1)));

        await _clock.WaitForTimerAsync(Start.Add(UpdateCoordinator.LongestWait));
        _clock.Sleep(TimeSpan.FromHours(16));
        _clock.Advance(TimeSpan.FromHours(1));

        // 17 hours have passed by the wall clock; 6 more hours awake reach the due time.
        await WaitForCheckTimerAsync(due);
        Assert.Equal(0, service.CheckCalls);
        _clock.Advance(due - _clock.GetUtcNow());
        await WaitUntilAsync(() => service.CheckCalls == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACheckThatHangsIsAbandonedAfterTwoMinutes(bool honoursCancellation)
    {
        // When it does not, only the coordinator's own timeout can end it.
        var service = new FakeUpdateService
        {
            OnCheck = async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, honoursCancellation ? token : _stop.Token);
                return null;
            },
        };
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        coordinator.CheckNow();
        await _clock.WaitForTimerAsync(Start + UpdateCoordinator.CheckTimeout);
        await WaitUntilAsync(() => service.CheckCalls == 1);
        await SettleAsync();
        _clock.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(0.1));
        await SettleAsync();
        Assert.Equal(UpdateProgress.Running, coordinator.State.Check);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Failed);

        Assert.Equal(TimeSpan.FromMinutes(2), UpdateCoordinator.CheckTimeout);
        Assert.True(_log.Contains("ERROR Update check failed (test feed, Stable)."));
        Assert.Empty(service.Downloads);
    }

    [Fact]
    public async Task ASlowCheckOfManyRequestsIsNotCutOff()
    {
        // On a slow link the release list and ten feed files, one after another, take far longer than
        // the 10 seconds each request may take on its own.
        var answer = new TaskCompletionSource<AvailableUpdate?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeUpdateService { OnCheck = _ => answer.Task };
        var coordinator = Run(service, Store(UpdateMode.Notify));

        coordinator.CheckNow();
        await WaitUntilAsync(() => service.CheckCalls == 1);
        _clock.Advance(TimeSpan.FromSeconds(60));
        answer.SetResult(Newer);
        await WaitUntilAsync(() => coordinator.State.Available == Newer);

        Assert.False(_log.HasFailures);
    }

    [Theory]
    [InlineData(UpdateMode.Off)]
    [InlineData(UpdateMode.Notify)]
    [InlineData(UpdateMode.Automatic)]
    [InlineData(null)]
    public async Task CheckNowWorksInEveryModeAndOnlyOnce(UpdateMode? mode)
    {
        var service = new FakeUpdateService();
        var store = Store(mode, lastCheckUtc: Start.AddHours(-1));
        var coordinator = Run(service, store);
        await SettleAsync();
        Assert.Equal(0, service.CheckCalls);

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Done);
        await SettleAsync();

        Assert.Equal(1, service.CheckCalls);
        Assert.Equal(Start, store.Current.Updates.LastCheckUtc);
        Assert.Equal(Start, coordinator.State.LastCheckUtc);
        Assert.Null(coordinator.State.Available);
    }

    [Fact]
    public async Task AskingForACheckThatAlreadyRunsDoesNotStartASecondOne()
    {
        var answer = new TaskCompletionSource<AvailableUpdate?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeUpdateService { OnCheck = _ => answer.Task };
        var coordinator = Run(service, Store(UpdateMode.Notify));
        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Running && service.CheckCalls == 1);

        coordinator.CheckNow();
        coordinator.CheckNow();
        answer.SetResult(null);
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Done);
        await SettleAsync();

        Assert.Equal(1, service.CheckCalls);
    }

    [Fact]
    public async Task ADownloadTheUserAskedForIsInstalledOnQuitAlsoWhenUpdatesAreOff()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        service.OnDownload = async (update, progress, _) =>
        {
            progress?.Report(40);
            await finish.Task;
            service.PendingUpdate = update;
        };
        var coordinator = Run(service, Store(UpdateMode.Off));
        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Available is not null);

        coordinator.Download();
        await WaitUntilAsync(() => coordinator.State.DownloadPercent == 40);
        Assert.Equal(UpdateProgress.Running, coordinator.State.Download);
        Assert.Equal(Newer, coordinator.State.Available);

        finish.SetResult();
        await WaitUntilAsync(() => coordinator.State.Ready == Newer);
        Assert.Equal(UpdateProgress.None, coordinator.State.Download);
        Assert.True(coordinator.ApplyPendingUpdateOnExit(sessionEnding: false));
    }

    [Fact]
    public async Task AFailedDownloadIsShownAndTriedAgainOnlyWhenAsked()
    {
        var service = new FakeUpdateService { OnDownload = (_, _, _) => throw new IOException("Disk full.") }.WithUpdate("0.0.2");
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Download == UpdateProgress.Failed);
        await SettleAsync();
        Assert.Single(service.Downloads);
        Assert.Contains("ERROR Download of 0.0.2 failed. | IOException", _log.Lines);
        Assert.Equal(Newer, coordinator.State.Available);

        service.OnDownload = null;
        coordinator.Download();
        await WaitUntilAsync(() => coordinator.State.Ready == Newer);
    }

    [Fact]
    public async Task ADownloadThatLeavesNoPackageCountsAsFailed()
    {
        // Otherwise it would be started again and again.
        var service = new FakeUpdateService { OnDownload = (_, _, _) => Task.CompletedTask }.WithUpdate("0.0.2");
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Download == UpdateProgress.Failed);
        await SettleAsync();

        Assert.Single(service.Downloads);
    }

    [Fact]
    public async Task OneYesIsOneDownload()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var coordinator = Run(service, Store(UpdateMode.Off));
        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Available is not null);
        coordinator.Download();
        await WaitUntilAsync(() => coordinator.State.Ready == Newer);

        // For example deleted by an antivirus program.
        service.PendingUpdate = null;
        coordinator.Refresh();
        await WaitUntilAsync(() => coordinator.State.Available == Newer);
        await SettleAsync();
        Assert.Single(service.Downloads);

        coordinator.Download();
        await WaitUntilAsync(() => coordinator.State.Ready == Newer);
        Assert.Equal(2, service.Downloads.Count);
    }

    [Fact]
    public async Task ADownloadThatMayNotBeInstalledIsNotStartedAgain()
    {
        // A feed that offers a pre-release on the stable channel.
        var service = new FakeUpdateService().WithUpdate("0.1.0-beta.1");
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        coordinator.CheckNow();
        await WaitUntilAsync(() => service.PendingUpdate is not null);
        await SettleAsync();

        Assert.Single(service.Downloads);
        Assert.Null(coordinator.State.Ready);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("0.0.1-rollback", false)]
    public async Task ADownloadedReleaseThatIsWithdrawnIsNotInstalled(string? offered, bool cannotBeDeleted)
    {
        var service = new FakeUpdateService { PendingUpdate = Newer, DiscardFailure = cannotBeDeleted ? new IOException("In use.") : null };
        service.OnCheck = _ => Task.FromResult(offered is null ? null : new AvailableUpdate(offered, IsDowngrade: true));
        var coordinator = Run(service, Store(UpdateMode.Notify));
        await WaitUntilAsync(() => coordinator.State.Ready == Newer);

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Done && coordinator.State.Ready is null);

        Assert.False(coordinator.ApplyPendingUpdateOnExit(sessionEnding: false));
        Assert.Equal(cannotBeDeleted, service.PendingUpdate is not null);
        AssertNeverInstalled(service);
    }

    [Fact]
    public async Task ACheckThatFailsKeepsTheDownloadedRelease()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer, OnCheck = _ => throw new IOException("Offline.") };
        var coordinator = Run(service, Store(UpdateMode.Notify));

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Failed);

        Assert.Equal(Newer, coordinator.State.Ready);
    }

    [Fact]
    public async Task APackageThatIsGoneIsNotSaidToBeReady()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer };
        var coordinator = Run(service, Store(UpdateMode.Notify));
        await WaitUntilAsync(() => coordinator.State.Ready == Newer);

        service.PendingUpdate = null;
        coordinator.Refresh();

        await WaitUntilAsync(() => coordinator.State.Ready is null);
    }

    [Fact]
    public async Task ANewerReleaseThanThePendingOneIsDownloaded()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer }.WithUpdate("0.0.3");
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Ready?.Version == "0.0.3");

        Assert.Equal([new AvailableUpdate("0.0.3", false)], service.Downloads);
    }

    [Fact]
    public async Task ARollbackIsReportedAsOne()
    {
        var service = new FakeUpdateService("0.0.3").WithUpdate("0.0.1", isDowngrade: true);
        var coordinator = Run(service, Store(UpdateMode.Automatic));

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Ready == new AvailableUpdate("0.0.1", IsDowngrade: true));

        Assert.Contains("INFO Rollback available: 0.0.3 -> 0.0.1 (test feed, Stable).", _log.Lines);
    }

    [Theory]
    [InlineData("0.2.0", null, UpdateChannel.Stable)]
    [InlineData("0.2.0-beta.1", null, UpdateChannel.Beta)]
    [InlineData("0.2.0", UpdateChannel.Beta, UpdateChannel.Beta)]
    [InlineData("0.2.0-beta.1", UpdateChannel.Stable, UpdateChannel.Stable)]
    public async Task TheCheckUsesTheChosenChannelOrTheBuildsOwn(string version, UpdateChannel? chosen, UpdateChannel expected)
    {
        var service = new FakeUpdateService(version);
        var coordinator = Run(service, Store(UpdateMode.Notify, channel: chosen));

        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Done);

        Assert.Equal([expected], service.CheckedChannels);
    }

    [Theory]
    [InlineData(UpdateMode.Off)]
    [InlineData(null)]
    public async Task TurningUpdatesOffWhileWaitingPreventsTheCheck(UpdateMode? off)
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Notify);
        var coordinator = Run(service, store);
        await _clock.WaitForTimerAsync(FirstCheck);

        Choose(coordinator, store, updates => updates with { Mode = off });
        await WaitUntilAsync(() => _log.Contains("Update checks are off."));
        _clock.Advance(TimeSpan.FromDays(2));
        await SettleAsync();

        Assert.Equal(0, service.CheckCalls);
    }

    [Fact]
    public async Task AnsweringYesLaterStartsTheChecks()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(mode: null);
        var coordinator = Run(service, store);
        await WaitUntilAsync(() => _log.Contains("Update checks are off."));
        _clock.Advance(TimeSpan.FromMinutes(10));

        Choose(coordinator, store, updates => updates with { Mode = UpdateMode.Notify });

        await WaitUntilAsync(() => coordinator.State.Available == Newer);
    }

    [Fact]
    public async Task TurningUpdatesOffStopsARunningCheck()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeUpdateService
        {
            OnCheck = async token =>
            {
                await HangAsync(cancelled, token);
                return null;
            },
        };
        var store = Store(UpdateMode.Notify);
        var coordinator = Run(service, store);
        coordinator.CheckNow();
        await WaitUntilAsync(() => service.CheckCalls == 1);

        Choose(coordinator, store, updates => updates with { Mode = UpdateMode.Off });

        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);
        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.None);
        await SettleAsync();
        Assert.Equal(1, service.CheckCalls);
        Assert.False(_log.HasFailures);
    }

    [Theory]
    [InlineData(UpdateMode.Off, false, true)]
    [InlineData(UpdateMode.Off, true, true)]
    [InlineData(UpdateMode.Notify, false, true)]
    [InlineData(UpdateMode.Notify, true, false)]
    public async Task ADownloadStopsWhenTheNewModeDoesNotAllowIt(UpdateMode newMode, bool asked, bool stops)
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeUpdateService { OnDownload = (_, _, token) => HangAsync(cancelled, token) }.WithUpdate("0.0.2");
        var store = Store(UpdateMode.Automatic);
        var coordinator = Run(service, store);
        coordinator.CheckNow();
        await WaitUntilAsync(() => service.Downloads.Count == 1);
        if (asked)
        {
            coordinator.Download();
        }

        Choose(coordinator, store, updates => updates with { Mode = newMode });
        if (stops)
        {
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);
            await WaitUntilAsync(() => coordinator.State.Download == UpdateProgress.None);
        }

        await SettleAsync();
        Assert.Equal(stops, cancelled.Task.IsCompleted);
        Assert.Single(service.Downloads);
        Assert.Equal(Newer, coordinator.State.Available);
        Assert.False(_log.HasFailures);
    }

    [Fact]
    public async Task ChoosingAutomaticDownloadsWhatWasFound()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Notify);
        var coordinator = Run(service, store);
        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Available is not null);

        Choose(coordinator, store, updates => updates with { Mode = UpdateMode.Automatic });

        await WaitUntilAsync(() => coordinator.State.Ready == Newer);
        Assert.Equal(1, service.CheckCalls);
    }

    [Fact]
    public async Task ChangingTheChannelForgetsWhatWasFoundAndChecksAgainAtOnce()
    {
        var service = new FakeUpdateService();
        service.OnCheck = _ => Task.FromResult(service.Channel == UpdateChannel.Beta ? new AvailableUpdate("0.1.0-beta.1", false) : null);
        var store = Store(UpdateMode.Notify, channel: UpdateChannel.Beta);
        var coordinator = Run(service, store);
        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Available is not null);

        Choose(coordinator, store, updates => updates with { Channel = UpdateChannel.Stable });

        await WaitUntilAsync(() => coordinator.State is { Available: null, Check: UpdateProgress.Done });
        Assert.Equal([UpdateChannel.Beta, UpdateChannel.Stable], service.CheckedChannels);
    }

    [Fact]
    public async Task ChangingTheChannelDuringACheckThrowsItsResultAway()
    {
        var beta = new TaskCompletionSource<AvailableUpdate?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeUpdateService();
        service.OnCheck = _ => service.Channel == UpdateChannel.Beta ? beta.Task : Task.FromResult<AvailableUpdate?>(null);
        var store = Store(UpdateMode.Automatic, channel: UpdateChannel.Beta);
        var coordinator = Run(service, store);
        coordinator.CheckNow();
        await WaitUntilAsync(() => service.CheckCalls == 1);

        // This check does not stop when it is told to, and still brings a result.
        Choose(coordinator, store, updates => updates with { Channel = UpdateChannel.Stable });
        beta.SetResult(new AvailableUpdate("0.1.0-beta.1", IsDowngrade: false));

        await WaitUntilAsync(() => service.CheckCalls == 2 && coordinator.State.Check == UpdateProgress.Done);
        Assert.Null(coordinator.State.Available);
        Assert.Empty(service.Downloads);
    }

    [Fact]
    public async Task WithUpdatesOffChangingTheChannelChecksNothing()
    {
        var service = new FakeUpdateService();
        var store = Store(UpdateMode.Off);
        var coordinator = Run(service, store);

        Choose(coordinator, store, updates => updates with { Channel = UpdateChannel.Beta });
        await SettleAsync();

        Assert.Equal(0, service.CheckCalls);
    }

    [Fact]
    public async Task ADownloadedPreReleaseIsNotInstalledOnTheStableChannel()
    {
        var service = new FakeUpdateService { PendingUpdate = new AvailableUpdate("0.1.0-beta.1", false) };
        var store = Store(UpdateMode.Automatic, lastCheckUtc: Start, channel: UpdateChannel.Beta);
        var coordinator = Run(service, store);
        await WaitUntilAsync(() => coordinator.State.Ready is not null);

        Choose(coordinator, store, updates => updates with { Channel = UpdateChannel.Stable });

        await WaitUntilAsync(() => coordinator.State.Ready is null);
        Assert.False(coordinator.ApplyPendingUpdateOnExit(sessionEnding: false));
        Assert.False(coordinator.ApplyPendingUpdateAtStartup([], startedByUpdater: false));
        AssertNeverInstalled(service);
    }

    [Fact]
    public async Task AStepBackToStableIsNotInstalledOnceTheUserIsOnTheBetaChannelAgain()
    {
        var service = new FakeUpdateService("0.2.0-beta.1");
        service.OnCheck = _ => Task.FromResult(service.Channel == UpdateChannel.Stable ? new AvailableUpdate("0.1.0", IsDowngrade: true) : null);
        var store = Store(UpdateMode.Automatic, channel: UpdateChannel.Stable);
        var coordinator = Run(service, store);
        coordinator.CheckNow();
        await WaitUntilAsync(() => coordinator.State.Ready is not null);

        Choose(coordinator, store, updates => updates with { Channel = UpdateChannel.Beta });

        await WaitUntilAsync(() => coordinator.State.Ready is null);
        Assert.False(coordinator.ApplyPendingUpdateOnExit(sessionEnding: false));
        AssertNeverInstalled(service);
    }

    [Fact]
    public async Task ACheckTimeThatCannotBeSavedPutsTheCheckOffForAnHour()
    {
        // For example, another program holds settings.json open.
        var service = new FakeUpdateService();
        var store = Store(UpdateMode.Notify);
        store.SaveFailure = new IOException("The file is in use.");
        Run(service, store);

        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await _clock.WaitForTimerAsync(FirstCheck.Add(UpdateCoordinator.LongestWait));
        Assert.Contains("ERROR The time of the update check could not be saved. | IOException", _log.Lines);
        Assert.Equal(0, service.CheckCalls);

        store.SaveFailure = null;
        _clock.Advance(UpdateCoordinator.LongestWait);
        await WaitUntilAsync(() => service.CheckCalls == 1);
        Assert.Equal(FirstCheck.Add(UpdateCoordinator.LongestWait), store.Current.Updates.LastCheckUtc);
    }

    [Fact]
    public async Task ACheckTheUserAskedForRunsAlsoWhenItsTimeCannotBeSaved()
    {
        var service = new FakeUpdateService();
        var store = Store(UpdateMode.Off);
        store.SaveFailure = new IOException("The file is in use.");
        var coordinator = Run(service, store);

        coordinator.CheckNow();

        await WaitUntilAsync(() => coordinator.State.Check == UpdateProgress.Done);
        Assert.Equal(Start, coordinator.State.LastCheckUtc);
    }

    [Fact]
    public async Task AResetFoundWhileTheTimeIsSavedStopsTheCheck()
    {
        // The settings file was broken by hand; saving finds that, and the answer about updates is gone.
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var store = Store(UpdateMode.Notify);
        store.OnSave = () => store.Current = new AppSettings();
        Run(service, store);

        await _clock.WaitForTimerAsync(FirstCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        await WaitUntilAsync(() => _log.Contains("Update checks are off."));

        Assert.Equal(0, service.CheckCalls);
    }

    [Fact]
    public async Task EachChangeOfStateIsReported()
    {
        var service = new FakeUpdateService().WithUpdate("0.0.2");
        var coordinator = Coordinator(service, Store(UpdateMode.Notify));
        var seen = new ConcurrentQueue<UpdateState>();
        coordinator.StateChanged += (_, _) => seen.Enqueue(coordinator.State);
        coordinator.CheckNow();
        _run = coordinator.RunAsync(_stop.Token);

        await WaitUntilAsync(() => seen.Any(state => state.Available is not null));

        Assert.Equal([UpdateProgress.Running, UpdateProgress.Done], seen.Select(state => state.Check));
    }

    [Fact]
    public void QuittingInstallsThePendingUpdateWithoutRestarting()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer };

        Assert.True(Coordinator(service, Store(UpdateMode.Notify)).ApplyPendingUpdateOnExit(sessionEnding: false));

        Assert.Equal(1, service.ApplyOnExitCalls);
        Assert.Empty(service.ApplyThenStartCalls);
        Assert.Contains("INFO Installing update 0.0.1 -> 0.0.2 after exit.", _log.Lines);
    }

    [Fact]
    public void QuittingWithNothingPendingDoesNothing()
    {
        var service = new FakeUpdateService();

        Assert.False(Coordinator(service, Store(UpdateMode.Automatic)).ApplyPendingUpdateOnExit(sessionEnding: false));
        Assert.Equal(0, service.ApplyOnExitCalls);
    }

    [Theory]
    [InlineData(UpdateMode.Off)]
    [InlineData(null)]
    public void QuittingWithoutTheUsersYesDoesNotInstall(UpdateMode? mode)
    {
        var service = new FakeUpdateService { PendingUpdate = Newer };

        Assert.False(Coordinator(service, Store(mode)).ApplyPendingUpdateOnExit(sessionEnding: false));
        Assert.Equal(0, service.ApplyOnExitCalls);
    }

    [Fact]
    public void TheChoiceIsReadAgainBeforeInstalling()
    {
        // Turned off as the last thing before quitting, without a word to the coordinator.
        var service = new FakeUpdateService { PendingUpdate = Newer };
        var store = Store(UpdateMode.Automatic);
        var coordinator = Coordinator(service, store);

        store.Current = new AppSettings { Updates = new() { Mode = UpdateMode.Off } };

        Assert.False(coordinator.ApplyPendingUpdateOnExit(sessionEnding: false));
        AssertNeverInstalled(service);
    }

    [Fact]
    public void AWindowsShutdownLeavesTheUpdateForLater()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer };

        Assert.False(Coordinator(service, Store(UpdateMode.Automatic)).ApplyPendingUpdateOnExit(sessionEnding: true));
        Assert.Equal(0, service.ApplyOnExitCalls);
        Assert.True(_log.Contains("Windows is ending the session"));
    }

    [Fact]
    public void AnInstallerThatFailsToStartIsLoggedNotThrown()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer, ApplyFailure = new InvalidOperationException("Update.exe is missing.") };

        Assert.False(Coordinator(service, Store(UpdateMode.Automatic)).ApplyPendingUpdateOnExit(sessionEnding: false));
        Assert.Contains("ERROR The update could not be installed on exit. | InvalidOperationException", _log.Lines);
    }

    [Fact]
    public void AnUpdateLeftFromAnEarlierRunIsInstalledAtStartupAndThenStarted()
    {
        var service = new FakeUpdateService { PendingUpdate = Newer };
        string[] arguments = ["--minimized"];

        Assert.True(Coordinator(service, Store(UpdateMode.Notify)).ApplyPendingUpdateAtStartup(arguments, startedByUpdater: false));

        Assert.Equal([arguments], service.ApplyThenStartCalls);
        Assert.Equal(0, service.ApplyOnExitCalls);
    }

    [Fact]
    public void AnUpdateStillPendingAfterTheInstallerRanIsNotRetried()
    {
        // Without this the program would hand over to the installer at every start, for ever.
        var service = new FakeUpdateService { PendingUpdate = Newer };

        Assert.False(Coordinator(service, Store(UpdateMode.Notify)).ApplyPendingUpdateAtStartup([], startedByUpdater: true));

        Assert.Empty(service.ApplyThenStartCalls);
        Assert.True(_log.HasFailures);
    }

    [Fact]
    public void StartupWithNothingPendingOrUpdatesOffStartsNormally()
    {
        var nothingPending = new FakeUpdateService();
        Assert.False(Coordinator(nothingPending, Store(UpdateMode.Automatic)).ApplyPendingUpdateAtStartup([], startedByUpdater: false));

        var off = new FakeUpdateService { PendingUpdate = Newer };
        Assert.False(Coordinator(off, Store(UpdateMode.Off)).ApplyPendingUpdateAtStartup([], startedByUpdater: false));

        Assert.Empty(nothingPending.ApplyThenStartCalls);
        Assert.Empty(off.ApplyThenStartCalls);
    }

    private static InMemorySettingsStore Store(UpdateMode? mode, DateTimeOffset? lastCheckUtc = null, UpdateChannel? channel = null) =>
        new(new AppSettings { Updates = new UpdateSettings { Mode = mode, LastCheckUtc = lastCheckUtc, Channel = channel } });

    // What the Settings page does.
    private static void Choose(UpdateCoordinator coordinator, InMemorySettingsStore store, Func<UpdateSettings, UpdateSettings> change)
    {
        store.Current = store.Current with { Updates = change(store.Current.Updates) };
        coordinator.Refresh();
    }

    // Ends only by being cancelled.
    private static async Task HangAsync(TaskCompletionSource cancelled, CancellationToken token)
    {
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }
        finally
        {
            cancelled.TrySetResult();
        }
    }

    private static void AssertNeverInstalled(FakeUpdateService service)
    {
        Assert.Equal(0, service.ApplyOnExitCalls);
        Assert.Empty(service.ApplyThenStartCalls);
    }

    // Gives the loop time to do something it should not do. A slow PC makes such a test weaker, never red.
    private static Task SettleAsync() => Task.Delay(50, TestContext.Current.CancellationToken);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true within 10 seconds.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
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

    private UpdateCoordinator Coordinator(FakeUpdateService service, InMemorySettingsStore store) =>
        new(service, () => store.Current.Updates, store, _clock, _log);

    private UpdateCoordinator Run(FakeUpdateService service, InMemorySettingsStore store)
    {
        var coordinator = Coordinator(service, store);
        _run = coordinator.RunAsync(_stop.Token);
        return coordinator;
    }
}
