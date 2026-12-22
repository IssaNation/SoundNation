using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Tests.Fakes;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Giving up on calls that do not come back.
/// </summary>
public sealed class TimeLimitTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task DisposingOfALateResultNeverHoldsUpTheCaller()
    {
        // The worst moment: the call comes back just after the wait was given up, and before the caller
        // goes on. The change of context is where the caller's code begins to run again.
        var time = new FakeTimeProvider();
        var call = new HangingGate();
        var disposal = new HangingGate();
        call.Hang();
        disposal.Hang();
        var armed = 0;
        using var called = new ManualResetEventSlim();
        var context = new AsyncLocal<bool>(change =>
        {
            if (change.ThreadContextChanged && change.CurrentValue && Interlocked.Exchange(ref armed, 0) == 1)
            {
                call.Release();
                called.Wait(TimeSpan.FromSeconds(5));
                Thread.Sleep(50);
            }
        });

        context.Value = true;
        var running = TimeLimit.RunAsync(
            () =>
            {
                call.Pass();
                called.Set();
                return 1;
            },
            Limit,
            time,
            onLateResult: _ => disposal.Pass());
        context.Value = false;
        try
        {
            await EngineBench.WaitUntilAsync(() => call.IsBlocking, "The call did not start.");
            Volatile.Write(ref armed, 1);
            var advance = Task.Run(() => time.Advance(Limit), TestContext.Current.CancellationToken);

            var (completed, _) = await running.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.False(completed);
            Assert.Equal(0, Volatile.Read(ref armed));
            await EngineBench.WaitUntilAsync(() => disposal.IsBlocking, "The late result was not disposed of.");
            disposal.Release();
            await advance;
        }
        finally
        {
            call.Release();
            disposal.Release();
        }
    }
}
