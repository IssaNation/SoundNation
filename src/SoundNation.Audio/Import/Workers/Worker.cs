using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Win32.SafeHandles;
using SoundNation.Core.Workers;

namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// The app's side of one process that decodes. Nothing that comes from it is used before it was checked.
/// </summary>
/// <remarks>One thread at a time talks to it. <see cref="Kill"/> and <see cref="Dispose"/> can come from any.</remarks>
internal sealed class Worker(IWorkerProcess process) : IDisposable
{
    // How long a process that broke off may take to have an exit code.
    private static readonly TimeSpan ExitTime = TimeSpan.FromSeconds(1);

    private volatile bool _isKilled;
    private bool _isBusy = true;

    /// <summary>Gets a value indicating whether it has finished its last work and can take more.</summary>
    public bool IsReady => !_isBusy && !_isKilled;

    /// <summary>Gets or sets what ends it when it has had nothing to do for a while.</summary>
    public ITimer? IdleTimer { get; set; }

    /// <summary>Gets or sets how often it has had nothing to do, which tells the timers apart.</summary>
    public int IdleTimes { get; set; }

    /// <summary>
    /// Ends the process. Whoever waits for its answer gets a <see cref="WorkerFailedException"/> a moment later.
    /// </summary>
    public void Kill()
    {
        _isKilled = true;
        process.Kill();
    }

    public void Dispose()
    {
        _isKilled = true;
        IdleTimer?.Dispose();
        process.Dispose();
    }

    /// <summary>
    /// Waits until the process has started.
    /// </summary>
    public void WaitUntilReady()
    {
        if (ReadHeader(out var length) != MessageKind.Hello || ReadContent(length)[0] != WorkerProtocol.Version)
        {
            throw WorkerFailedException.BadAnswer();
        }

        Finish();
    }

    /// <summary>
    /// Gives the process a file; see <see cref="IWorkerProcess.Share"/>.
    /// </summary>
    public long Share(SafeFileHandle file)
    {
        try
        {
            return process.Share(file);
        }
        catch (Exception exception) when (exception is Win32Exception or ObjectDisposedException)
        {
            _isBusy = true;
            throw Ended(exception);
        }
    }

    public void Send(MessageKind kind, ReadOnlySpan<byte> content)
    {
        _isBusy = true;
        try
        {
            WorkerProtocol.Write(process.Requests, kind, content);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            throw Ended(exception);
        }
    }

    /// <summary>
    /// Waits for the next message.
    /// </summary>
    /// <param name="length">The length of its content, which fits its kind. Read all of it.</param>
    /// <returns>Its kind.</returns>
    /// <exception cref="WorkerFailedException">The process has ended, or it is no message.</exception>
    public MessageKind ReadHeader(out int length)
    {
        Span<byte> header = stackalloc byte[WorkerProtocol.HeaderBytes];
        ReadContent(header);
        var kind = (MessageKind)header[0];
        length = BinaryPrimitives.ReadInt32LittleEndian(header[1..]);
        var (min, max) = WorkerProtocol.Lengths(kind);
        return length >= min && length <= max ? kind : throw WorkerFailedException.BadAnswer();
    }

    /// <summary>Reads a content into new memory.</summary>
    public byte[] ReadContent(int length)
    {
        var content = new byte[length];
        ReadContent(content);
        return content;
    }

    public void ReadContent(Span<byte> content)
    {
        try
        {
            process.Answers.ReadExactly(content);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            throw Ended(exception);
        }
    }

    /// <summary>
    /// Notes that the last message of an answer was read, so the process can be used again.
    /// </summary>
    public void Finish() => _isBusy = false;

    private WorkerFailedException Ended(Exception exception) => new(
        process.WaitForExit(ExitTime) is { } code
            ? string.Create(CultureInfo.InvariantCulture, $"ended with 0x{code:X8}")
            : "broke off",
        exception);
}
