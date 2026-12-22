using System.Security.AccessControl;
using System.Security.Principal;

namespace SoundNation.Platform.Windows.Tests;

public sealed class SingleInstanceTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    // A fresh ID per test, so tests never meet each other or a running copy of SoundNation.
    private readonly string _applicationId = $"SoundNation.Tests.{Guid.NewGuid():N}";

    [Fact]
    public void TheFirstCopyIsFirstAndALaterCopyIsNot()
    {
        using var first = new SingleInstance(_applicationId);
        using var second = new SingleInstance(_applicationId);

        Assert.True(first.IsFirstInstance);
        Assert.False(second.IsFirstInstance);
    }

    [Fact]
    public void TheSlotIsFreeAgainOnceTheFirstCopyIsGone()
    {
        var first = new SingleInstance(_applicationId);
        first.Dispose();

        using var next = new SingleInstance(_applicationId);

        Assert.True(next.IsFirstInstance);
    }

    [Fact]
    public void AWaitingCopyDoesNotKeepTheSlotOnceTheFirstCopyIsGone()
    {
        // The waiting copy's handle keeps the mutex in existence, but the slot is its ownership.
        var first = new SingleInstance(_applicationId);
        using var waiting = new SingleInstance(_applicationId);
        first.Dispose();

        using var next = new SingleInstance(_applicationId);

        Assert.False(waiting.IsFirstInstance);
        Assert.True(next.IsFirstInstance);
    }

    [Fact]
    public void ACopyThatCouldNotActivateTheFirstCopyClaimsTheSlotOnceItIsFree()
    {
        // As when the first copy exits, for example to install an update, while a second one starts.
        var first = new SingleInstance(_applicationId);
        first.ListenForActivation();
        using var second = new SingleInstance(_applicationId);
        first.Dispose();

        Assert.False(second.TryActivateFirstInstance(TimeSpan.FromMilliseconds(200)));
        Assert.True(second.TryClaimSlot());
        Assert.True(second.IsFirstInstance);

        using var third = new SingleInstance(_applicationId);
        Assert.False(third.IsFirstInstance);
    }

    [Fact]
    public async Task ACopyCanWaitForTheFirstCopyToGo()
    {
        // As when the first copy still saves the user's sounds and settings.
        var first = new SingleInstance(_applicationId);
        using var second = new SingleInstance(_applicationId);

        var claim = Task.Run(() => second.TryClaimSlot(TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(claim.IsCompleted);
        first.Dispose();

        Assert.True(await claim);
        Assert.True(second.IsFirstInstance);
    }

    [Fact]
    public void ACopyGivesUpWhenTheFirstCopyStays()
    {
        using var first = new SingleInstance(_applicationId);
        using var second = new SingleInstance(_applicationId);

        Assert.False(second.TryClaimSlot(TimeSpan.FromMilliseconds(50)));
        Assert.False(second.IsFirstInstance);
    }

    [Fact]
    public void TheSlotCannotBeClaimedWhileTheFirstCopyHoldsIt()
    {
        using var first = new SingleInstance(_applicationId);
        using var second = new SingleInstance(_applicationId);

        Assert.False(second.TryClaimSlot());
        Assert.False(second.IsFirstInstance);
        Assert.True(first.TryClaimSlot());
    }

    [Fact]
    public void TheSlotIsTakenOverWhenTheCopyHoldingItEndsWithoutReleasingIt()
    {
        // As when the first copy is killed: the thread that owns the mutex ends without releasing it,
        // while a handle (here this test's, otherwise a waiting copy's) keeps the mutex in existence.
        Mutex? abandoned = null;
        var killed = new Thread(() =>
        {
            abandoned = new Mutex(initiallyOwned: false, $@"Local\{SingleInstance.ScopedName(_applicationId)}");
            abandoned.WaitOne();
        });
        killed.Start();
        killed.Join();
        using var handle = abandoned!;

        using var next = new SingleInstance(_applicationId);

        Assert.True(next.IsFirstInstance);
    }

    [Fact]
    public async Task TheFirstCopyCanBeDisposedOnAnotherThread()
    {
        var first = new SingleInstance(_applicationId);
        using var waiting = new SingleInstance(_applicationId);

        await Task.Run(first.Dispose, TestContext.Current.CancellationToken);

        Assert.True(waiting.TryClaimSlot());
    }

    [Fact]
    public void AMutexThisCopyMayNotOpenMeansAnotherCopyHoldsTheSlot()
    {
        // A copy started as administrator can create the mutex with an access list that keeps a normal
        // copy out. Here only SYSTEM may open it.
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, domainSid: null), MutexRights.FullControl, AccessControlType.Allow));
        using var other = MutexAcl.Create(initiallyOwned: false, $@"Local\{SingleInstance.ScopedName(_applicationId)}", out var createdNew, security);
        Assert.True(createdNew);

        using var copy = new SingleInstance(_applicationId);

        Assert.False(copy.IsFirstInstance);
        Assert.False(copy.TryActivateFirstInstance(TimeSpan.FromMilliseconds(200)));
        Assert.False(copy.TryClaimSlot());
    }

    [Fact]
    public void DifferentApplicationIdsDoNotShareASlot()
    {
        using var first = new SingleInstance(_applicationId);
        using var other = new SingleInstance(_applicationId + ".other");

        Assert.True(other.IsFirstInstance);
    }

    [Fact]
    public async Task ALaterCopyActivatesTheFirstCopy()
    {
        using var first = new SingleInstance(_applicationId);
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.ActivationRequested += (_, _) => activated.TrySetResult();
        first.ListenForActivation();

        using var second = new SingleInstance(_applicationId);
        var delivered = second.TryActivateFirstInstance(Patience);

        Assert.True(delivered);
        await activated.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheFirstCopyKeepsListeningAfterAnActivation()
    {
        using var first = new SingleInstance(_applicationId);
        var count = 0;
        var twice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.ActivationRequested += (_, _) =>
        {
            if (Interlocked.Increment(ref count) == 2)
            {
                twice.TrySetResult();
            }
        };
        first.ListenForActivation();

        using var second = new SingleInstance(_applicationId);
        Assert.True(second.TryActivateFirstInstance(Patience));
        Assert.True(second.TryActivateFirstInstance(Patience));

        await twice.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void AfterStopListeningNoActivationIsAcceptedButTheSlotIsKept()
    {
        // Once the first copy's window has closed for good, a later copy must not be told it was let in.
        using var first = new SingleInstance(_applicationId);
        var activations = 0;
        first.ActivationRequested += (_, _) => Interlocked.Increment(ref activations);
        first.ListenForActivation();

        first.StopListening();
        using var second = new SingleInstance(_applicationId);

        Assert.False(second.TryActivateFirstInstance(TimeSpan.FromMilliseconds(200)));
        Assert.False(second.TryClaimSlot());
        Assert.Equal(0, Volatile.Read(ref activations));
    }

    [Fact]
    public void ActivationFailsQuietlyWhenNoCopyIsListening()
    {
        using var first = new SingleInstance(_applicationId);
        using var second = new SingleInstance(_applicationId);

        Assert.False(second.TryActivateFirstInstance(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void OnlyTheFirstCopyMayListen()
    {
        using var first = new SingleInstance(_applicationId);
        using var second = new SingleInstance(_applicationId);

        Assert.Throws<InvalidOperationException>(second.ListenForActivation);
    }
}
