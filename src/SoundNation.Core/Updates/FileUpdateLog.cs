using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace SoundNation.Core.Updates;

/// <summary>
/// Appends updater events to a text file, one line each. When the file passes a size limit it is
/// renamed to <c>.old</c> (replacing the previous one) and a new file is started, so two files at
/// most are kept. Logging never throws: a log that cannot be written is skipped. Logs that write to
/// the same file in one process take turns, so no line is lost between them.
/// </summary>
public sealed class FileUpdateLog : IUpdateLog
{
    /// <summary>
    /// The size, in bytes, at which the file is set aside and a new one started.
    /// </summary>
    public const long MaxFileBytes = 512 * 1024;

    // No byte order mark, so the file reads the same in every viewer.
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // One gate per file, shared by every log on that file. The app's start code and the updater each
    // make their own log on updates.log; with a gate each, two writes at the same moment would lose one.
    private static readonly ConcurrentDictionary<string, Lock> Gates = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _filePath;
    private readonly TimeProvider _clock;
    private readonly Lock _gate;

    /// <summary>
    /// Creates a log that writes to <paramref name="filePath"/>. The file and its folder are created on the first write.
    /// </summary>
    /// <param name="filePath">The full path of the log file.</param>
    /// <param name="clock">The source of the timestamps.</param>
    public FileUpdateLog(string filePath, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(clock);

        _filePath = Path.GetFullPath(filePath);
        _clock = clock;
        _gate = Gates.GetOrAdd(_filePath, static _ => new Lock());
    }

    /// <summary>
    /// Gets the full path of the log file.
    /// </summary>
    public string FilePath => _filePath;

    /// <inheritdoc/>
    public void Info(string message) => Write("INFO ", message, exception: null);

    /// <inheritdoc/>
    public void Failure(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append(_clock.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ').Append(message);
        if (exception is not null)
        {
            // The type and message are enough to diagnose a failed check; stack traces would mostly be
            // Velopack's and HttpClient's internals.
            line.Append(" | ").Append(exception.GetType().FullName).Append(": ").Append(exception.Message);
        }

        line.Append(Environment.NewLine);

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
                var info = new FileInfo(_filePath);
                if (info.Exists && info.Length >= MaxFileBytes)
                {
                    File.Move(_filePath, _filePath + ".old", overwrite: true);
                }

                File.AppendAllText(_filePath, line.ToString(), Utf8NoBom);
            }
            catch (IOException)
            {
                // Another process holds the file, or the disk is full: drop this line.
            }
            catch (UnauthorizedAccessException)
            {
                // The folder is read-only: drop this line.
            }
        }
    }
}
