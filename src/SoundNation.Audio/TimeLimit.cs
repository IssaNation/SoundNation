namespace SoundNation.Audio;

/// <summary>
/// Runs blocking calls into drivers and other people's code on a pool thread, and gives up on those that
/// do not come back.
/// </summary>
internal static class TimeLimit
{
    /// <summary>
    /// Runs <paramref name="work"/> and waits for it for at most <paramref name="limit"/>. Its exceptions
    /// come through.
    /// </summary>
    /// <param name="work">The blocking call.</param>
    /// <param name="limit">How long to wait.</param>
    /// <param name="time">The clock.</param>
    /// <param name="onLateResult">Gets a result that arrives after the wait was given up, to dispose of it. Runs on the pool, and nothing waits for it.</param>
    /// <returns>Whether the call came back in time, and its result.</returns>
    public static async Task<(bool Completed, T? Result)> RunAsync<T>(Func<T> work, TimeSpan limit, TimeProvider time, Action<T>? onLateResult = null)
    {
        // The timer first, so that it runs by the time the call does.
        using var cancelDelay = new CancellationTokenSource();
        var delay = Task.Delay(limit, time, cancelDelay.Token);
        var running = Task.Run(work);
        var first = await Task.WhenAny(running, delay).ConfigureAwait(false);
        await cancelDelay.CancelAsync().ConfigureAwait(false);
        if (first == running)
        {
            return (true, await running.ConfigureAwait(false));
        }

        // On the pool also when the call has come back by now: disposing of its result can hang too, and
        // must not hold up the caller.
        _ = Task.Run(() => FinishLateAsync(running, onLateResult), CancellationToken.None);
        return (false, default);
    }

    /// <summary>Runs a call without a result; see the other overload.</summary>
    public static async Task<bool> RunAsync(Action work, TimeSpan limit, TimeProvider time)
    {
        var (completed, _) = await RunAsync(
            () =>
            {
                work();
                return true;
            },
            limit,
            time).ConfigureAwait(false);
        return completed;
    }

    private static async Task FinishLateAsync<T>(Task<T> running, Action<T>? onLateResult)
    {
        try
        {
            var result = await running.ConfigureAwait(false);
            onLateResult?.Invoke(result);
        }
        catch (Exception)
        {
            // Whoever asked has already moved on and reported that the call hung.
        }
    }
}
