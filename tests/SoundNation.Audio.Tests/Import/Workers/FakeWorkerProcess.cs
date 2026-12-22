using System.ComponentModel;
using System.IO.Pipelines;
using Microsoft.Win32.SafeHandles;
using SoundNation.Audio.Import.Workers;
using SoundNation.Core.Workers;

namespace SoundNation.Audio.Tests.Import.Workers;

/// <summary>
/// A process that is only a thread, and does what a test wants. It has ended when that returns.
/// </summary>
internal sealed class FakeWorkerProcess : IWorkerProcess
{
    /// <summary>What <see cref="Decoding"/> draws, whatever it gets.</summary>
    public static readonly DrawnPicture Picture = new(1, 2, [1, 2, 3, 4, 5, 6, 7, 8]);

    private readonly Pipe _requests = new(new(pauseWriterThreshold: 0));
    private readonly Pipe _answers = new(new(pauseWriterThreshold: 0));
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="run">What it does with its requests and answers. Killing it only ends the requests, so it must
    /// return then.</param>
    public FakeWorkerProcess(Action<Stream, Stream> run)
    {
        Requests = _requests.Writer.AsStream();
        Answers = _answers.Reader.AsStream();
        var thread = new Thread(() =>
        {
            run(_requests.Reader.AsStream(), _answers.Writer.AsStream());
            _answers.Writer.Complete();
            _ended.SetResult();
        });
        thread.IsBackground = true;
        thread.Start();
    }

    public Stream Requests { get; }

    public Stream Answers { get; }

    public bool IsKilled { get; private set; }

    public bool IsDisposed { get; private set; }

    /// <summary>Gets a value indicating whether it cannot be given a file, as one that has just ended.</summary>
    public bool RefusesFiles { get; init; }

    /// <summary>
    /// Starts one that decodes, as the real one does.
    /// </summary>
    public static FakeWorkerProcess Decoding(bool refusesFiles = false) => new((requests, answers) => DecodeWorker.Run(requests, answers, OpenShared, _ => (0, Picture))) { RefusesFiles = refusesFiles };

    /// <summary>
    /// Starts one that says hello, waits for its first request and then does something else.
    /// </summary>
    public static FakeWorkerProcess Answering(Action<Stream> answer) => new((requests, answers) =>
    {
        WorkerProtocol.Write(answers, MessageKind.Hello, [WorkerProtocol.Version]);
        if (requests.ReadByte() >= 0)
        {
            answer(answers);
        }
    });

    /// <summary>
    /// Starts one that never says anything.
    /// </summary>
    public static FakeWorkerProcess Silent() => new((requests, _) => WaitForKill(requests));

    public static void WaitForKill(Stream requests) => requests.CopyTo(Stream.Null);

    public long Share(SafeFileHandle file) => RefusesFiles ? throw new Win32Exception() : file.DangerousGetHandle();

    public void Kill()
    {
        IsKilled = true;
        _requests.Writer.Complete();
    }

    public int? WaitForExit(TimeSpan limit) => _ended.Task.Wait(limit) ? 7 : null;

    public void Dispose()
    {
        Kill();
        IsDisposed = true;
    }

    // The file stays open: it belongs to the test, unlike the handle of its own that a real process gets.
    private static FileStream OpenShared(long handle) => new(new SafeFileHandle((nint)handle, ownsHandle: false), FileAccess.Read);
}
