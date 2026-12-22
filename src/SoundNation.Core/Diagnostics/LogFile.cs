using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace SoundNation.Core.Diagnostics;

/// <summary>
/// A text file that only grows at its end, up to a size limit. When it passes the limit it is renamed to
/// <c>.old</c> (replacing the previous one) and a new file is started, so two files at most are kept.
/// Writing never throws: what cannot be written is skipped. Users of the same file in one process take
/// turns, so nothing is lost between them.
/// </summary>
public sealed class LogFile
{
    /// <summary>
    /// The size, in bytes, at which the file is set aside and a new one started.
    /// </summary>
    public const long MaxBytes = 512 * 1024;

    // Longer than any write takes, unless the disk hangs. Then a line is less important than the program.
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(1);

    // No byte order mark, so the file reads the same in every viewer.
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // One gate per file, shared by everything that writes to it: with a gate each, two writes at the same
    // moment would lose one.
    private static readonly ConcurrentDictionary<string, Lock> Gates = new(StringComparer.OrdinalIgnoreCase);

    private readonly Lock _gate;

    /// <summary>
    /// Creates it. The file and its folder are created on the first write.
    /// </summary>
    /// <param name="filePath">The full path of the file.</param>
    public LogFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        FilePath = Path.GetFullPath(filePath);
        _gate = Gates.GetOrAdd(FilePath, static _ => new Lock());
    }

    /// <summary>
    /// Gets the full path of the file.
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// Gets a time as it is written at the start of a line.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <returns>The time in UTC, for example <c>2026-12-20T09:30:05.250Z</c>.</returns>
    public static string FormatTime(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Adds text to the end of the file.
    /// </summary>
    /// <param name="text">Whole lines, with their line ends.</param>
    public void Append(string text)
    {
        if (!_gate.TryEnter(TurnTimeout))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length >= MaxBytes)
            {
                File.Move(FilePath, FilePath + ".old", overwrite: true);
            }

            File.AppendAllText(FilePath, text, Utf8NoBom);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another process holds the file, the disk is full, or the folder is read-only: skip it.
        }
        finally
        {
            _gate.Exit();
        }
    }

    /// <summary>
    /// Reads the end of the file, and of the one set aside when the file is still short.
    /// </summary>
    /// <param name="count">The largest number of lines.</param>
    /// <returns>The lines, the oldest first. What cannot be read is left out.</returns>
    public IReadOnlyList<string> ReadLastLines(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (!_gate.TryEnter(TurnTimeout))
        {
            return [];
        }

        try
        {
            var lines = Read(FilePath);
            if (lines.Length < count)
            {
                lines = [.. Read(FilePath + ".old"), .. lines];
            }

            return lines[Math.Max(0, lines.Length - count)..];
        }
        finally
        {
            _gate.Exit();
        }
    }

    private static string[] Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
