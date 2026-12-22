namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// A point in a fake driver call that a test can block, as a driver that hangs does.
/// </summary>
internal sealed class HangingGate
{
    // How long a blocked call waits to be released before the test fails rather than hangs.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private TaskCompletionSource? _hanging;
    private int _waiting;

    /// <summary>Gets a value indicating whether a call is blocked here.</summary>
    public bool IsBlocking => Volatile.Read(ref _waiting) > 0;

    public void Hang() => Volatile.Write(ref _hanging, new TaskCompletionSource());

    public void Release() => Interlocked.Exchange(ref _hanging, null)?.SetResult();

    /// <summary>Called by the fake driver.</summary>
    public void Pass()
    {
        if (Volatile.Read(ref _hanging) is not { } hanging)
        {
            return;
        }

        Interlocked.Increment(ref _waiting);
        try
        {
            Assert.True(hanging.Task.Wait(Limit), "A fake driver call was never released.");
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
    }
}
