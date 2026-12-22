using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Workers;

namespace SoundNation.Audio.Tests.Import.Workers;

/// <summary>
/// Sounds come out of another process as they would out of this one, and nothing it answers does harm.
/// </summary>
public sealed class WorkerSoundDecoderTests : IDisposable
{
    private static readonly SoundDecodeOptions OneSecond = new() { MaxDuration = TimeSpan.FromSeconds(1) };

    // A block of 100 frames.
    private static readonly byte[] Block = Message(MessageKind.Samples, new byte[800]);

    private readonly string _path = Path.GetTempFileName();
    private readonly List<FakeWorkerProcess> _processes = [];
    private readonly List<string> _log = [];
    private WorkerPool? _pool;

    /// <summary>Gets what a process that is broken, or was taken over, can answer.</summary>
    public static TheoryData<string, byte[]> BadAnswers => new()
    {
        { "nothing", [] },
        { "an unknown kind", Message((MessageKind)250, []) },
        { "no kind", Message(0, []) },
        { "a second hello", Message(MessageKind.Hello, [WorkerProtocol.Version]) },
        { "a request", Message(MessageKind.DrawPicture, []) },
        { "a picture", Header(MessageKind.Picture, 100) },
        { "the start of a large request", Header(MessageKind.DrawPicture, WorkerProtocol.MaxPictureBytes) },
        { "half a header", [(byte)MessageKind.Samples, 0] },
        { "half a block", Block[..^400] },
        { "a block that is too large", Header(MessageKind.Samples, (WorkerProtocol.MaxSamples * sizeof(float)) + 8) },
        { "a block of 2 GB", Header(MessageKind.Samples, int.MaxValue) },
        { "a negative size", Header(MessageKind.Samples, -8) },
        { "the smallest size", Header(MessageKind.Samples, int.MinValue) },
        { "half a frame", Message(MessageKind.Samples, new byte[804]) },
        { "half a sample", Message(MessageKind.Samples, new byte[802]) },
        { "a sound that breaks off", Block },
        { "a sound that is too long", [.. Enumerable.Repeat(Block, 481).SelectMany(block => block), .. End()] },
        { "an end without a sound", End() },
        { "an unknown format", [.. Block, .. End(format: 200)] },
        { "no sample rate", [.. Block, .. End(sampleRate: 0)] },
        { "a negative sample rate", [.. Block, .. End(sampleRate: -48_000)] },
        { "a sample rate that is too high", [.. Block, .. End(sampleRate: int.MaxValue)] },
        { "no channels", [.. Block, .. End(channels: 0)] },
        { "too many channels", [.. Block, .. End(channels: 9)] },
        { "an unknown warning", [.. Block, .. End(warnings: [99, 0, 0, 0, 0, 0, 0, 0, 0])] },
        { "half a warning", [.. Block, .. End(warnings: [0, 0, 0])] },
        { "too many warnings", [.. Block, .. Header(MessageKind.SoundEnd, 6 + (9 * 1000))] },
        { "a detail that is too long", Header(MessageKind.Refused, 1_000_000) },
        { "a refusal without a reason", Message(MessageKind.Refused, []) },
        { "an error without a code", Message(MessageKind.FileError, [1]) },
    };

    public void Dispose()
    {
        _pool?.Dispose();
        Assert.All(_processes, process => Assert.True(process.IsDisposed));
        File.Delete(_path);
    }

    [Theory]
    [InlineData("vorbis-22k-mono.ogg")]
    [InlineData("opus-51.opus")]
    public void ASoundIsTheSameAsWithoutAProcess(string name)
    {
        var file = CorpusFiles.Read(name);
        var expected = CorpusFiles.Decode(file, "wrong.mp3");

        var sound = Decode(file, "wrong.mp3", null, () => FakeWorkerProcess.Decoding());

        Assert.Equal(expected.Clip.ToArray(), sound.Clip.ToArray());
        Assert.Equal(expected.Analysis, sound.Analysis);
        Assert.Equal(expected.Warnings.Select(warning => warning.Message), sound.Warnings.Select(warning => warning.Message));
        Assert.NotEmpty(sound.Warnings);
    }

    [Theory]
    [InlineData("aiff.aiff")]
    [InlineData("flac-in-ogg.oga")]
    [InlineData("vorbis-51.ogg")]
    public void ARefusalIsTheSameAsWithoutAProcess(string name)
    {
        var file = CorpusFiles.ReadRefused(name);
        var expected = Assert.Throws<SoundDecodeException>(() => CorpusFiles.Decode(file));

        var exception = Assert.Throws<SoundDecodeException>(() => Decode(file, null, null, () => FakeWorkerProcess.Decoding()));

        Assert.Equal((expected.Failure, expected.Message), (exception.Failure, exception.Message));
        Assert.Single(_processes);
    }

    [Fact]
    public void ALimitIsToldWithItsNumbers()
    {
        var options = new SoundDecodeOptions { MaxDuration = TimeSpan.FromSeconds(0.5) };
        var file = CorpusFiles.Read("vorbis-44k.ogg");
        var expected = Assert.Throws<SoundDecodeException>(() => CorpusFiles.Decode(file, options: options));

        var exception = Assert.Throws<SoundDecodeException>(() => Decode(file, null, options, () => FakeWorkerProcess.Decoding()));

        Assert.Equal((SoundDecodeFailure.TooLong, expected.Message), (exception.Failure, exception.Message));
    }

    [Theory]
    [MemberData(nameof(BadAnswers), DisableDiscoveryEnumeration = true)]
    public void ABadAnswerCostsTheFileAndNotMore(string what, byte[] answer)
    {
        Assert.NotNull(what);

        var exception = Assert.Throws<SoundDecodeException>(() => Decode([1], null, OneSecond, () => FakeWorkerProcess.Answering(answers => answers.Write(answer))));

        Assert.Equal(SoundDecodeFailure.Damaged, exception.Failure);
        Assert.Equal(2, _processes.Count);
        Assert.All(_processes, process => Assert.True(process.IsDisposed));
    }

    [Fact]
    public void SamplesThatAreNoSoundAreCorrected()
    {
        float[] sent = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, float.MinValue, 0.5f];

        var sound = Decode([1], null, OneSecond, () => FakeWorkerProcess.Answering(answers =>
        {
            answers.Write(Message(MessageKind.Samples, MemoryMarshal.AsBytes(sent)));
            answers.Write(End());
        }));

        var samples = sound.Clip.ToArray();
        Assert.All(samples, sample => Assert.InRange(sample, -1000, 1000));
        Assert.Equal([0, 0, 0], samples[..3]);
        Assert.Equal(0.5f, samples[5]);
    }

    [Fact]
    public void ADetailCannotForgeTheLog()
    {
        var exception = Assert.Throws<SoundDecodeException>(() => Decode([1], null, null, () => FakeWorkerProcess.Answering(answers =>
            answers.Write(Message(MessageKind.Refused, [200, 200, 0xFF, 0xFF, 0xFF, 0xFF, .. "a\r\nb\u001B"u8])))));

        Assert.Equal(SoundDecodeFailure.Damaged, exception.Failure);
        Assert.Equal("a  b ", exception.TechnicalDetail);
        Assert.Single(_processes);
    }

    [Fact]
    public void AFileThatCannotBeReadIsNotDamaged()
    {
        const int Unplugged = unchecked((int)0x80070037);

        var exception = Assert.Throws<IOException>(() => Decode([1], null, null, () => FakeWorkerProcess.Answering(answers =>
            answers.Write(Message(MessageKind.FileError, BitConverter.GetBytes(Unplugged))))));

        Assert.Equal(Unplugged, exception.HResult);
        Assert.Single(_processes);
    }

    [Fact]
    public void AProcessWithoutMemoryIsNotUsedAgain()
    {
        Assert.ThrowsAny<OutOfMemoryException>(() => Decode([1], null, null, () => FakeWorkerProcess.Answering(answers =>
            answers.Write(Message(MessageKind.NoMemory, [])))));

        Assert.True(Assert.Single(_processes).IsDisposed);
    }

    [Fact]
    public void AProcessThatCannotBeGivenAFileIsNotUsedAgain()
    {
        Assert.Throws<SoundDecodeException>(() => Decode([1], null, null, () => FakeWorkerProcess.Decoding(refusesFiles: true)));

        Assert.Equal(2, _processes.Count);
        Assert.All(_processes, process => Assert.True(process.IsDisposed));
    }

    [Fact]
    public void AProcessThatDiesIsReplacedOnce()
    {
        var file = CorpusFiles.Read("opus-mono.opus");

        var sound = Decode(file, null, null, () => _processes.Count == 0 ? FakeWorkerProcess.Answering(answers => answers.Write(Block)) : FakeWorkerProcess.Decoding());

        // Nothing of the first try is left in it.
        Assert.Equal(CorpusFiles.Decode(file).Clip.ToArray(), sound.Clip.ToArray());
        Assert.Equal("The process that decodes files ended with 0x00000007.", Assert.Single(_log));
    }

    [Fact]
    public void TheNextFileIsReadAfterOneThatKills()
    {
        Assert.Throws<SoundDecodeException>(() => Decode([1], null, null, () => _processes.Count < 2 ? FakeWorkerProcess.Answering(_ => { }) : FakeWorkerProcess.Decoding()));

        Assert.NotEqual(0, Decode(CorpusFiles.Read("opus-mono.opus")).Clip.FrameCount);
        Assert.Equal(3, _processes.Count);
    }

    [Theory]
    [InlineData("while it starts")]
    [InlineData("before it answers")]
    [InlineData("in the middle")]
    public async Task CancellingEndsTheProcess(string when)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decoding = Task.Run(
            () => Decode([1], null, null, () => new((requests, answers) =>
            {
                if (when != "while it starts")
                {
                    WorkerProtocol.Write(answers, MessageKind.Hello, [WorkerProtocol.Version]);
                    requests.ReadExactly(new byte[WorkerProtocol.HeaderBytes + 16]);
                }

                if (when == "in the middle")
                {
                    answers.Write(Block);
                    answers.Write(Block.AsSpan(0, 100));
                }

                reached.SetResult();
                FakeWorkerProcess.WaitForKill(requests);
            }), cancellation.Token),
            TestContext.Current.CancellationToken);
        await reached.Task;

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decoding);
        Assert.True(Assert.Single(_processes).IsKilled);
        Assert.Empty(_log);
    }

    private static byte[] Header(MessageKind kind, int length)
    {
        var header = new byte[WorkerProtocol.HeaderBytes];
        WorkerProtocol.WriteHeader(header, kind, length);
        return header;
    }

    private static byte[] Message(MessageKind kind, ReadOnlySpan<byte> content) => [.. Header(kind, content.Length), .. content];

    private static byte[] End(byte format = 0, int sampleRate = 48_000, byte channels = 2, byte[]? warnings = null)
    {
        var content = new byte[6];
        content[0] = format;
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(1), sampleRate);
        content[5] = channels;
        return Message(MessageKind.SoundEnd, [.. content, .. warnings ?? []]);
    }

    private DecodedSound Decode(byte[] file, string? name, SoundDecodeOptions? options, Func<FakeWorkerProcess> start, CancellationToken? cancellationToken = null)
    {
        _pool = new(
            _ =>
            {
                var process = start();
                _processes.Add(process);
                return process;
            },
            _log.Add);
        return Decode(file, name, options, cancellationToken);
    }

    private DecodedSound Decode(byte[] file, string? name = null, SoundDecodeOptions? options = null, CancellationToken? cancellationToken = null)
    {
        File.WriteAllBytes(_path, file);
        using var stream = File.OpenRead(_path);
        return new WorkerSoundDecoder(_pool!).Decode(stream, name, options, cancellationToken ?? TestContext.Current.CancellationToken);
    }
}
