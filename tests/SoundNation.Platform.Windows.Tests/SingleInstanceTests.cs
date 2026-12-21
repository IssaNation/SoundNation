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
