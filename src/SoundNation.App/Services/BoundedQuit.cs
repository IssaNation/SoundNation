using SoundNation.App.Diagnostics;

namespace SoundNation.App.Services;

/// <summary>
/// Runs the last steps of the app side by side, so that one that hangs neither holds up the others nor keeps
/// the app from closing.
/// </summary>
internal static class BoundedQuit
{
    /// <summary>
    /// Runs the steps on the thread pool and waits for them.
    /// </summary>
    /// <param name="limit">How long to wait in all.</param>
    /// <param name="log">Told which steps failed or did not finish.</param>
    /// <param name="steps">What to do, each with a name for the log. None may need the calling thread.</param>
    public static void Run(TimeSpan limit, Action<string> log, IReadOnlyList<(string Name, Func<Task> Step)> steps)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(steps);

        // Task.WhenAny does not throw, whatever became of the step.
        var running = steps.Select(step => (step.Name, Task: Task.Run(step.Step))).ToList();
        Task.WaitAll([.. running.Select(step => Task.WhenAny(step.Task))], limit);
        foreach (var (name, task) in running)
        {
            if (!task.IsCompleted)
            {
                log($"Quitting did not wait any longer for {name}.");
            }
            else if (task.Exception?.InnerException is { } error)
            {
                log($"Closing {name} failed: {AppLog.Describe(error)}");
            }
        }
    }
}
