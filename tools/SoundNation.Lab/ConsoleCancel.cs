namespace SoundNation.Lab;

/// <summary>Lets Ctrl+C end a soak early with its summary, instead of killing the process.</summary>
internal sealed class ConsoleCancel : IDisposable
{
    private readonly CancellationTokenSource _pressed = new();

    public ConsoleCancel()
    {
        Console.CancelKeyPress += OnCancelKeyPress;
    }

    public bool Requested => _pressed.IsCancellationRequested;

    /// <summary>Waits for <paramref name="delay"/> or until Ctrl+C; throws only when <paramref name="stop"/> is cancelled.</summary>
    public async Task DelayAsync(TimeSpan delay, CancellationToken stop)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(_pressed.Token, stop);
        try
        {
            await Task.Delay(delay, either.Token);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
        }
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= OnCancelKeyPress;
        _pressed.Dispose();
    }

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        _pressed.Cancel();
    }
}
