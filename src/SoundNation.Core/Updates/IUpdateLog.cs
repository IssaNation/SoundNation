namespace SoundNation.Core.Updates;

/// <summary>
/// Where the updater writes what it did. Update failures are only ever logged, never shown in a dialog.
/// </summary>
public interface IUpdateLog
{
    /// <summary>
    /// Records a normal event.
    /// </summary>
    /// <param name="message">What happened.</param>
    void Info(string message);

    /// <summary>
    /// Records a failure.
    /// </summary>
    /// <param name="message">What failed.</param>
    /// <param name="exception">The cause, if known.</param>
    void Failure(string message, Exception? exception = null);
}
