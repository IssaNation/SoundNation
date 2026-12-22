using SoundNation.Core.Diagnostics;

namespace SoundNation.Core.Updates;

/// <summary>
/// Writes updater events to a <see cref="LogFile"/>, one line each.
/// </summary>
/// <remarks>
/// The messages of exceptions are written as they are and can hold paths and addresses, so this file is not
/// part of what "Copy diagnostics" copies.
/// </remarks>
public sealed class FileUpdateLog : IUpdateLog
{
    private readonly LogFile _file;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Creates a log that writes to <paramref name="filePath"/>. The file and its folder are created on the first write.
    /// </summary>
    /// <param name="filePath">The full path of the log file.</param>
    /// <param name="clock">The source of the timestamps.</param>
    public FileUpdateLog(string filePath, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);

        _file = new(filePath);
        _clock = clock;
    }

    /// <inheritdoc/>
    public void Info(string message) => Write("INFO ", message);

    /// <inheritdoc/>
    public void Failure(string message, Exception? exception = null)
    {
        // The type and message are enough to diagnose a failed check; stack traces would mostly be
        // Velopack's and HttpClient's internals.
        Write("ERROR", exception is null ? message : $"{message} | {exception.GetType().FullName}: {exception.Message}");
    }

    private void Write(string level, string message) =>
        _file.Append($"{LogFile.FormatTime(_clock.GetUtcNow())} {level} {message}{Environment.NewLine}");
}
