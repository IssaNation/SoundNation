using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Import.Workers;

namespace SoundNation.Audio.Tests.Import.Workers;

/// <summary>
/// Processes start when they are needed, are used again, and end when they are not.
/// </summary>
public sealed class WorkerPoolTests : IDisposable
{
    private readonly FakeTimeProvider _clock = new();
    private readonly List<FakeWorkerProcess> _processes = [];
    private readonly List<string> _log = [];
    private readonly WorkerPool _pool;
    private Func<bool, FakeWorkerProcess> _start = _ => FakeWorkerProcess.Decoding();

    public WorkerPoolTests() => _pool = new(Start, _log.Add, _clock);

    public void Dispose()
    {
        _pool.Dispose();
        Assert.All(_processes, process => Assert.True(process.IsDisposed));
    }

    [Fact]
    public void NothingIsStartedBeforeItIsNeeded() => Assert.Empty(_processes);

    [Fact]
    public void AProcessIsUsedAgain()
    {
        Assert.Equal([1, 2, 3], Draw());
        Assert.Equal([1, 2, 3], Draw());

        Assert.Single(_processes);
    }

    [Fact]
    public void AProcessWithoutWorkEnds()
    {
        Draw();
        _clock.Advance(WorkerPool.IdleTime - TimeSpan.FromSeconds(1));
        Draw();
        _clock.Advance(WorkerPool.IdleTime - TimeSpan.FromSeconds(1));
        Assert.False(_processes[0].IsDisposed);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(_processes[0].IsDisposed);

        Draw();
        Assert.Equal(2, _processes.Count);
    }

    [Fact]
    public async Task EachCallerHasAProcessOfItsOwn()
    {
        using var both = new Barrier(2);
        var callers = Enumerable.Range(0, 2).Select(_ => Task.Run(() => _pool.Run(
            worker =>
            {
                both.SignalAndWait(TestContext.Current.CancellationToken);
                return worker;
            },
            TestContext.Current.CancellationToken)));

        var workers = await Task.WhenAll(callers);

        Assert.NotSame(workers[0], workers[1]);
        Assert.Equal(2, _processes.Count);
    }

    [Fact]
    public async Task ClosingEndsWorkUnderWay()
    {
        var atWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Task.Run(
            () => _pool.Run(
                worker =>
                {
                    atWork.SetResult();
                    return worker.ReadHeader(out _);
                },
                CancellationToken.None),
            TestContext.Current.CancellationToken);
        await atWork.Task;

        _pool.Dispose();

        await Assert.ThrowsAsync<OperationCanceledException>(() => run);
        Assert.Throws<OperationCanceledException>(Draw);
        Assert.Single(_processes);
        Assert.Empty(_log);
    }

    [Fact]
    public void AProcessThatOnlyStartsWithItsRightsHasThem()
    {
        _start = withoutRights => withoutRights ? new((_, _) => { }) : FakeWorkerProcess.Decoding();

        Draw();
        _clock.Advance(WorkerPool.IdleTime);
        Draw();

        // The second time it is not even tried without them.
        Assert.Equal(3, _processes.Count);
        Assert.Contains("only starts with the rights of the user", Assert.Single(_log), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProcessThatNeverGetsReadyIsGivenUp()
    {
        _start = withoutRights => withoutRights ? FakeWorkerProcess.Silent() : FakeWorkerProcess.Decoding();
        var drawing = Task.Run(Draw, TestContext.Current.CancellationToken);

        // Until the time is up for the first one, and no further: the second one needs a moment too.
        while (!IsFirstKilled())
        {
            _clock.Advance(WorkerPool.StartTime);
            await Task.Yield();
        }

        Assert.Equal([1, 2, 3], await drawing);
        Assert.True(_processes[0].IsDisposed);

        bool IsFirstKilled()
        {
            lock (_processes)
            {
                return _processes.Count > 0 && _processes[0].IsKilled;
            }
        }
    }

    [Fact]
    public void WithoutAProcessNothingIsDecoded()
    {
        _start = _ => new((_, _) => { });

        Assert.Throws<IOException>(Draw);
        Assert.Throws<IOException>(Draw);
        Assert.Contains("could not be started", Assert.Single(_log), StringComparison.Ordinal);

        _start = _ => FakeWorkerProcess.Decoding();
        Assert.Equal([1, 2, 3], Draw());
    }

    [Fact]
    public void AnotherVersionIsNotUsed()
    {
        _start = _ => new((_, answers) => WorkerProtocol.Write(answers, MessageKind.Hello, [WorkerProtocol.Version + 1]));

        Assert.Throws<IOException>(Draw);
    }

    [Theory]
    [InlineData(MessageKind.Samples, 800)]
    [InlineData(MessageKind.Picture, 0)]
    [InlineData(MessageKind.Picture, WorkerProtocol.MaxPngBytes + 1)]
    [InlineData(MessageKind.Picture, int.MaxValue)]
    [InlineData(MessageKind.Picture, -1)]
    [InlineData(MessageKind.PictureRefused, 2)]
    internal void ABadAnswerIsNoPicture(MessageKind kind, int length)
    {
        _start = _ => FakeWorkerProcess.Answering(answers =>
        {
            var header = new byte[WorkerProtocol.HeaderBytes];
            WorkerProtocol.WriteHeader(header, kind, length);
            answers.Write(header);
        });

        Assert.Equal((null, null), new WorkerPictureDrawer(_pool).Draw([1], CancellationToken.None));
        Assert.Equal(2, _processes.Count);
    }

    private FakeWorkerProcess Start(bool withoutRights)
    {
        var process = _start(withoutRights);
        lock (_processes)
        {
            _processes.Add(process);
        }

        return process;
    }

    private byte[]? Draw() => new WorkerPictureDrawer(_pool).Draw([1], CancellationToken.None).Png;
}
