using System.Diagnostics;
using System.Text;
using SoundNation.Core.Diagnostics;

namespace SoundNation.App.Diagnostics;

/// <summary>
/// The log of the app, <c>app.log</c>: when it started and stopped, how the devices and the library are doing, and
/// what went wrong. The user can copy its last lines to send them to somebody.
/// </summary>
/// <remarks>
/// <para>So it must hold nothing personal: no names of sounds, files or devices, no paths, addresses, device IDs or
/// keys. An exception's message can have any of these, so only <see cref="Describe"/> is written.</para>
/// <para>Writing is for any thread except an audio thread, because a line takes memory. It never waits for the disk:
/// the lines are written in the background, in order.</para>
/// </remarks>
internal sealed class AppLog : IDisposable
{
    /// <summary>The name of the file in the folder for logs.</summary>
    public const string FileName = "app.log";

    // How long quitting or a crash waits for a slow disk.
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromMilliseconds(500);

    // Only a disk that hangs lets this many lines wait. More are dropped.
    private const int MaxWaiting = 1000;

    private readonly LogFile _file;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly List<string> _waiting = [];
    private Task _writer = Task.CompletedTask;
    private bool _isWriting;

    /// <param name="logsDirectory">The folder for logs. It is made with the first line.</param>
    /// <param name="clock">The source of the timestamps.</param>
    public AppLog(string logsDirectory, TimeProvider clock)
    {
        _file = new(Path.Combine(logsDirectory, FileName));
        _clock = clock;
    }

    /// <summary>
    /// Gets what may be written about an exception: its type and its error code, never its message.
    /// </summary>
    public static string Describe(Exception exception) => $"{exception.GetType().Name} 0x{exception.HResult:X8}";

    /// <summary>
    /// Writes a line, soon.
    /// </summary>
    /// <param name="message">What happened, without anything personal.</param>
    public void Write(string message)
    {
        lock (_gate)
        {
            if (_waiting.Count >= MaxWaiting)
            {
                return;
            }

            _waiting.Add($"{LogFile.FormatTime(_clock.GetUtcNow())} {message}{Environment.NewLine}");
            if (!_isWriting)
            {
                _isWriting = true;
                _writer = Task.Run(WriteWaiting);
            }
        }
    }

    /// <summary>
    /// Writes an exception that ends the program, with where it came from, and waits until it is on the disk.
    /// </summary>
    /// <param name="exception">The exception.</param>
    public void WriteCrash(Exception exception)
    {
        var text = new StringBuilder("SoundNation ends because of an unhandled exception.");
        for (var current = exception; current is not null; current = current.InnerException)
        {
            // Without file names, which hold the paths of whoever built the program.
            text.AppendLine().Append(Describe(current)).AppendLine().Append(new StackTrace(current, fNeedFileInfo: false).ToString().TrimEnd());
        }

        Write(text.ToString());
        Flush(FlushTimeout);
    }

    /// <summary>
    /// Reads the last lines of the file, after those still on their way to it.
    /// </summary>
    /// <param name="count">The largest number of lines.</param>
    public IReadOnlyList<string> ReadLastLines(int count)
    {
        Flush(FlushTimeout);
        return _file.ReadLastLines(count);
    }

    /// <summary>
    /// Waits, but not long, until everything is written. The log can still be used afterwards.
    /// </summary>
    public void Dispose() => Flush(FlushTimeout);

    private void Flush(TimeSpan limit)
    {
        Task writer;
        lock (_gate)
        {
            writer = _writer;
        }

        writer.Wait(limit);
    }

    private void WriteWaiting()
    {
        while (true)
        {
            string text;
            lock (_gate)
            {
                if (_waiting.Count == 0)
                {
                    _isWriting = false;
                    return;
                }

                text = string.Concat(_waiting);
                _waiting.Clear();
            }

            _file.Append(text);
        }
    }
}
