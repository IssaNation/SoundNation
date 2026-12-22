using Avalonia.Threading;

namespace SoundNation.App.Services;

/// <summary>
/// Runs an action on the UI thread soon after it was asked for, however often and from whichever thread.
/// Requests that come before it ran are one: events only say "look again", so once is enough.
/// </summary>
/// <param name="action">Looks at the state as it is when it runs.</param>
internal sealed class UiRefresh(Action action) : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.UIThread;
    private int _pending;
    private volatile bool _disposed;

    /// <summary>
    /// Asks for a run. Never waits for the UI thread.
    /// </summary>
    public void Request()
    {
        if (!_disposed && Interlocked.Exchange(ref _pending, 1) == 0)
        {
            _dispatcher.Post(Run);
        }
    }

    public void Dispose() => _disposed = true;

    private void Run()
    {
        // Taken back first: what happens while the action runs asks for another run.
        Volatile.Write(ref _pending, 0);
        if (!_disposed)
        {
            action();
        }
    }
}
