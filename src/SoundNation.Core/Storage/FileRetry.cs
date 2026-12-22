namespace SoundNation.Core.Storage;

/// <summary>
/// Repeats a rename that failed, because virus scanners and search indexers often hold a new file open
/// for a moment.
/// </summary>
internal static class FileRetry
{
    private static readonly int[] DelaysInMilliseconds = [50, 150, 400];

    /// <summary>
    /// Runs the action, and up to three times more while it fails with an I/O or access error. The last
    /// error is thrown.
    /// </summary>
    public static async Task RunAsync(Action action)
    {
        foreach (var delay in DelaysInMilliseconds)
        {
            try
            {
                action();
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(delay).ConfigureAwait(false);
            }
        }

        action();
    }
}
