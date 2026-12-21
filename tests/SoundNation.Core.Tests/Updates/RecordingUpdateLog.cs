using System.Collections.Concurrent;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

/// <summary>
/// Keeps the log lines in memory, as "INFO message" or "ERROR message | ExceptionType".
/// </summary>
internal sealed class RecordingUpdateLog : IUpdateLog
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyList<string> Lines => [.. _lines];

    public bool HasFailures => _lines.Any(line => line.StartsWith("ERROR", StringComparison.Ordinal));

    public void Info(string message) => _lines.Enqueue($"INFO {message}");

    public void Failure(string message, Exception? exception = null) =>
        _lines.Enqueue(exception is null ? $"ERROR {message}" : $"ERROR {message} | {exception.GetType().Name}");

    public bool Contains(string fragment) => _lines.Any(line => line.Contains(fragment, StringComparison.Ordinal));
}
