using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Win32.SafeHandles;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Audio.Tests.Import.Workers;
using SoundNation.Audio.VoiceChanging;
using SoundNation.Audio.VoiceInput;
using SoundNation.Core.Workers;
using static SoundNation.Audio.Tests.Fakes.EngineBench;

namespace SoundNation.Audio.Tests;

/// <summary>
/// The app's side of the process that changes the voice, with one that only halves its level.
/// </summary>
public sealed class VoiceChangerTests : IDisposable
{
    private const int Piece = 5;

    private readonly string _folder = Directory.CreateTempSubdirectory("SoundNation.Tests.").FullName;
    private readonly FakeTimeProvider _time = new();
    private readonly List<string> _log = [];
    private readonly List<FakeVoiceHelper> _helpers = [];
    private readonly VoiceSession _session = new();
    private readonly VoiceChanger _changer;
    private long _sequence;

    public VoiceChangerTests() => _changer = new(Start, new VoiceChangerTiming(Piece), Log, _time);

    // What the next processes are, in order. After them come ordinary ones.
    private Queue<Func<FakeVoiceHelper>> Next { get; } = [];

    private FakeVoiceHelper Helper => _helpers[^1];

    // Whether the next processes stop reading after their first request.
    private bool ReadsOnlyOnce { get; set; }

    public void Dispose()
    {
        foreach (var helper in _helpers)
        {
            helper.MayStart.Set();
            helper.MayLoad.Set();
            helper.MayChange.Set();
        }

        _changer.Dispose();
        for (var tries = 1; Directory.Exists(_folder); tries++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException) when (tries < 100)
            {
                // What it started last can still be reading a voice.
                Thread.Sleep(20);
            }
        }
    }

    [Fact]
    public async Task EveryBlockComesBackChangedWithItsOwnHeader()
    {
        await BecomeReadyAsync();
        var link = Connect();

        Speak(link, 2 * Piece, 0.4f);
        var heard = await HearAsync(link, 2 * Piece);

        Assert.Equal(Enumerable.Range(0, 2 * Piece).Select(number => (long)number), heard.Select(block => block.Header.Sequence));
        Assert.All(heard, block => Assert.Equal((link.Session, block.Header.Sequence * 100_000), (block.Header.Session, block.Header.CaptureTime)));
        Assert.All(heard, block => Assert.All(block.Samples, sample => Assert.Equal(0.4f * FakeVoiceHelper.Gain, sample)));
        Assert.Equal([VoiceBlockMarks.SessionStart, .. Enumerable.Repeat(VoiceBlockMarks.None, (2 * Piece) - 1)], heard.Select(block => block.Header.Marks));
        Assert.Equal([(0u, true), (1u, false)], Helper.Pieces);
        Assert.Equal(ExternalSourceHealth.Ready, link.Health.Health);
    }

    [Fact]
    public async Task ItSaysWhatItIsDoing()
    {
        var seen = new ConcurrentQueue<VoiceChangerState>();
        var helper = new FakeVoiceHelper();
        helper.MayStart.Reset();
        helper.MayLoad.Reset();
        Next.Enqueue(() => helper);
        _changer.StatusChanged += () => seen.Enqueue(_changer.Status.State);
        Assert.Equal(VoiceChangerState.Off, _changer.Status.State);

        _changer.Use(Voice("a"));
        Assert.Equal(VoiceChangerState.Starting, _changer.Status.State);
        helper.MayStart.Set();
        await UntilAsync(VoiceChangerState.Loading);
        helper.MayLoad.Set();
        await UntilAsync(VoiceChangerState.Ready);
        _changer.Stop();

        Assert.Equal(VoiceChangerState.Off, _changer.Status.State);
        Assert.True(helper.Process.IsKilled);
        await WaitUntilAsync(() => helper.Process.IsDisposed, "The process was not cleared away.");
        Assert.Equal(VoiceChangerState.Starting, seen.First());
        Assert.Empty(_log);
    }

    [Fact]
    public async Task ItGetsTheFilesAsHandlesAndTheSettingsWithThem()
    {
        await BecomeReadyAsync(Voice("a", index: true) with { Pitch = 7, Formant = -1.5, IndexRate = 0.25, VolumeRate = 0.75 });

        var order = Assert.Single(Helper.Voices);
        Assert.NotEqual(0, order.Model);
        Assert.NotEqual(0, order.Index);
        Assert.NotEqual(order.Model, order.Index);
        Assert.Equal((7, -1.5, 0.25, 0.75), (order.Pitch, order.Formant, order.IndexRate, order.VolumeRate));
        Assert.Equal((Piece, 15, 400), (order.Piece, order.Crossfade, order.History));
    }

    [Fact]
    public async Task OtherSettingsNeedNoOtherVoice()
    {
        var voice = Voice("a");
        await BecomeReadyAsync(voice);

        _changer.Use(voice with { Pitch = 3 });

        Assert.Equal(VoiceChangerState.Ready, _changer.Status.State);
        await WaitUntilAsync(() => Helper.Settings.Length > 0, "It did not get the settings.");
        Assert.Equal(3, Assert.Single(Helper.Settings).Pitch);
        Assert.Single(Helper.Voices);
        Assert.Equal(0, Helper.Voices[0].Index);
    }

    [Fact]
    public async Task OfSeveralVoicesInARowTheLastOneIsUsed()
    {
        var helper = new FakeVoiceHelper();
        helper.MayLoad.Reset();
        Next.Enqueue(() => helper);
        _changer.Use(Voice("a") with { Pitch = 1 });
        await WaitUntilAsync(() => helper.Voices.Length == 1, "It did not get the voice.");

        _changer.Use(Voice("b") with { Pitch = 2 });
        _changer.Use(Voice("c") with { Pitch = 3 });
        helper.MayLoad.Set();

        await WaitUntilAsync(() => helper.Voices.Length == 2, "It did not get the other voice.");
        await UntilAsync(VoiceChangerState.Ready);
        Assert.Equal([1, 3], helper.Voices.Select(order => order.Pitch));
        Assert.Single(_helpers);
    }

    [Fact]
    public async Task AVoiceThatIsRefusedCanBeTriedAgainAndLeavesTheProcessAsItIs()
    {
        Next.Enqueue(() => new() { Load = number => number == 1 ? """{"state":"refused","code":"voice","detail":"no\u0007pe"}""" : """{"state":"ready"}""" });
        var voice = Voice("a");

        _changer.Use(voice);
        await UntilAsync(VoiceChangerState.Failed);
        Assert.Equal((VoiceChangerProblem.Voice, "no pe"), (_changer.Status.Problem, _changer.Status.Detail));
        Assert.Equal("The voice cannot be used. no pe", Assert.Single(_log));

        _changer.Use(voice);
        await UntilAsync(VoiceChangerState.Ready);
        Assert.Single(_helpers);
    }

    [Fact]
    public async Task AVoiceWhoseFileIsGoneIsNoReasonToEndTheProcess()
    {
        var voice = Voice("a", index: true);
        File.Delete(voice.Index!);

        _changer.Use(voice);
        await UntilAsync(VoiceChangerState.Failed);
        Assert.Equal(VoiceChangerProblem.FileUnreadable, _changer.Status.Problem);
        Assert.Empty(Helper.Voices);

        _changer.Use(voice with { Index = null });
        await UntilAsync(VoiceChangerState.Ready);
        Assert.Single(_helpers);
    }

    [Theory]
    [InlineData("graphics-card", VoiceChangerProblem.GraphicsCard)]
    [InlineData("memory", VoiceChangerProblem.Memory)]
    [InlineData("engine", VoiceChangerProblem.Engine)]
    [InlineData("something new", VoiceChangerProblem.Engine)]
    public async Task AnEngineThatCannotStartSaysWhy(string code, VoiceChangerProblem problem)
    {
        Next.Enqueue(() => new() { Start = $$"""{"state":"failed","code":"{{code}}","detail":"Because."}""" });

        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Failed);

        Assert.Equal((problem, "Because."), (_changer.Status.Problem, _changer.Status.Detail));
        Assert.True(Helper.Process.IsDisposed);
    }

    [Fact]
    public async Task AProcessThatDoesNotStartIsAFailure()
    {
        Next.Enqueue(() => throw new Win32Exception(2));

        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Failed);

        Assert.Equal(VoiceChangerProblem.Engine, _changer.Status.Problem);
        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);
    }

    [Fact]
    public async Task AfterTheProcessHasEndedAnotherOneStarts()
    {
        await BecomeReadyAsync();
        var link = Connect();

        Helper.Process.Kill();
        await UntilAsync(VoiceChangerState.Failed);
        Assert.Equal((VoiceChangerProblem.Engine, "It ended with 0x00000007."), (_changer.Status.Problem, _changer.Status.Detail));
        Assert.Equal(ExternalSourceHealth.Failed, link.Health.Health);

        // What is said meanwhile is lost, but the session goes on where the voice comes back.
        Speak(link, Piece, 0.8f);
        await WaitUntilAsync(() => _changer.PiecesLeftOut == 1, "It was not read.");
        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);
        Speak(link, 2 * Piece, 0.4f);
        var heard = await HearAsync(link, Piece);

        Assert.All(heard, block => Assert.InRange(block.Header.Sequence, Piece, 3 * Piece));
        Assert.Equal(VoiceBlockMarks.SessionStart, heard[0].Header.Marks);
        Assert.Equal(2, _helpers.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task AProcessThatHangsIsEnded(int stage)
    {
        var helper = new FakeVoiceHelper();
        (stage switch
        {
            1 => helper.MayStart,
            2 => helper.MayLoad,
            _ => helper.MayChange,
        }).Reset();
        Next.Enqueue(() => helper);
        _changer.Use(Voice("a"));
        var link = Connect();
        await UntilAsync(stage switch
        {
            1 => VoiceChangerState.Starting,
            2 => VoiceChangerState.Loading,
            _ => VoiceChangerState.Ready,
        });
        await WaitUntilAsync(() => _helpers.Count == 1, "It was not started.");
        if (stage == 3)
        {
            Speak(link, Piece, 0.4f);
            await WaitUntilAsync(() => helper.Pieces.Length == 1, "It did not get the piece.");
        }

        // Nothing is ended for one second without an answer.
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(helper.Process.IsKilled);
        for (var seconds = 0; seconds < 130 && !helper.Process.IsKilled; seconds++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        // All of that time can be over before the process that was started is known here, and then the next second ends it.
        await WaitUntilAsync(
            () =>
            {
                _time.Advance(TimeSpan.FromSeconds(1));
                return helper.Process.IsKilled;
            },
            "It was not ended.");
        helper.MayStart.Set();
        helper.MayLoad.Set();
        helper.MayChange.Set();
        await UntilAsync(VoiceChangerState.Failed);
        Assert.Equal(VoiceChangerProblem.NoAnswer, _changer.Status.Problem);
    }

    [Fact]
    public async Task OneThatHasNothingToDoIsNotEnded()
    {
        await BecomeReadyAsync();
        Connect();

        for (var minutes = 0; minutes < 10; minutes++)
        {
            for (var seconds = 0; seconds < 60; seconds++)
            {
                _time.Advance(TimeSpan.FromSeconds(1));
            }
        }

        Assert.False(Helper.Process.IsKilled);
        Assert.Equal(VoiceChangerState.Ready, _changer.Status.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnAnswerThatMakesNoSenseEndsTheProcess(int kind)
    {
        Next.Enqueue(() => new()
        {
            InPlaceOfAPiece = answers =>
            {
                var piece = new byte[8 + (Piece * Block * sizeof(float))];
                piece[0] = 9;
                switch (kind)
                {
                    case 0:
                        // One that it was not asked for.
                        FakeVoiceHelper.Answer(answers, VoiceHelperProtocol.Answer.Piece, piece);
                        break;
                    case 1:
                        FakeVoiceHelper.Answer(answers, VoiceHelperProtocol.Answer.Piece, piece.AsSpan(4));
                        break;
                    case 2:
                        FakeVoiceHelper.Answer(answers, VoiceHelperProtocol.Answer.State, "{"u8);
                        break;
                    case 3:
                        FakeVoiceHelper.Answer(answers, VoiceHelperProtocol.Answer.State, """{"state":"waiting"}"""u8);
                        break;
                    default:
                        FakeVoiceHelper.Answer(answers, (VoiceHelperProtocol.Answer)77, []);
                        break;
                }
            },
        });
        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);
        var link = Connect();

        Speak(link, Piece, 0.4f);
        await UntilAsync(VoiceChangerState.Failed);

        Assert.Equal((VoiceChangerProblem.Engine, "It gave an answer that makes no sense."), (_changer.Status.Problem, _changer.Status.Detail));
        Assert.True(Helper.Process.IsDisposed);
        Assert.Equal(0, link.Output.Count);
    }

    [Fact]
    public async Task ANewSessionLeavesNothingOfTheOldOne()
    {
        await BecomeReadyAsync();
        var link = Connect();
        Speak(link, Piece + 3, 0.8f);
        await HearAsync(link, Piece);

        _session.Begin(1);
        _sequence = 0;
        Speak(link, Piece, 0.4f);
        var heard = await HearAsync(link, Piece);

        Assert.All(heard, block => Assert.All(block.Samples, sample => Assert.Equal(0.4f * FakeVoiceHelper.Gain, sample)));
        Assert.Equal(VoiceBlockMarks.SessionStart, heard[0].Header.Marks);
        Assert.Equal([(0u, true), (1u, true)], Helper.Pieces);
    }

    [Fact]
    public async Task AfterAGapItBeginsAnew()
    {
        await BecomeReadyAsync();
        var link = Connect();
        Speak(link, Piece + 2, 0.8f);
        _sequence += 4;
        Speak(link, Piece, 0.4f);

        var heard = await HearAsync(link, 2 * Piece);

        Assert.Equal([0, 1, 2, 3, 4, 11, 12, 13, 14, 15], heard.Select(block => block.Header.Sequence));
        Assert.Equal([(0u, true), (1u, true)], Helper.Pieces);
    }

    [Fact]
    public async Task WhenItIsTooSlowPiecesAreLeftOut()
    {
        var helper = new FakeVoiceHelper();
        helper.MayChange.Reset();
        Next.Enqueue(() => helper);
        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);
        var link = Connect();

        Speak(link, 4 * Piece, 0.4f);
        await WaitUntilAsync(() => _changer.PiecesLeftOut == 2, "It was not read.");
        helper.MayChange.Set();
        await HearAsync(link, 2 * Piece);
        Speak(link, Piece, 0.4f);
        var heard = await HearAsync(link, Piece);

        Assert.Equal(4 * Piece, heard[0].Header.Sequence);
        Assert.Equal([(0u, true), (1u, false), (2u, true)], helper.Pieces);
        Assert.Equal(VoiceChangerState.Ready, _changer.Status.State);
    }

    [Fact]
    public async Task ItStaysReadyWhileTheVoiceBusDoesNotUseIt()
    {
        var helper = new FakeVoiceHelper();
        helper.MayChange.Reset();
        Next.Enqueue(() => helper);
        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);
        var before = Connect();
        Speak(before, Piece, 0.8f);
        await WaitUntilAsync(() => helper.Pieces.Length == 1, "It did not get the piece.");

        _changer.Disconnect();
        helper.MayChange.Set();
        _sequence = 0;
        var after = Connect();
        Speak(after, Piece, 0.4f);
        var heard = await HearAsync(after, Piece);

        Assert.All(heard, block => Assert.All(block.Samples, sample => Assert.Equal(0.4f * FakeVoiceHelper.Gain, sample)));
        Assert.Equal(0, before.Output.Count);
        Assert.Single(_helpers);
    }

    [Fact]
    public async Task StoppingWhileItStartsEndsTheProcess()
    {
        var helper = new FakeVoiceHelper();
        helper.MayStart.Reset();
        Next.Enqueue(() => helper);
        _changer.Use(Voice("a"));
        await WaitUntilAsync(() => _helpers.Count == 1, "It was not started.");

        _changer.Stop();
        helper.MayStart.Set();

        await WaitUntilAsync(() => helper.Process.IsDisposed, "The process was not cleared away.");
        Assert.Equal(VoiceChangerState.Off, _changer.Status.State);
        Assert.Empty(helper.Voices);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task WhatTheEngineSaysIsLoggedWithinLimits()
    {
        Next.Enqueue(() => new()
        {
            InPlaceOfAPiece = answers =>
            {
                for (var line = 0; line < 1000; line++)
                {
                    FakeVoiceHelper.Answer(answers, VoiceHelperProtocol.Answer.Log, Encoding.UTF8.GetBytes($"line {line}\r\n"));
                }

                FakeVoiceHelper.Answer(answers, VoiceHelperProtocol.Answer.State, """{"state":"failed","code":"memory"}"""u8);
            },
        });
        _changer.Use(Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);

        Speak(Connect(), Piece, 0.4f);
        await UntilAsync(VoiceChangerState.Failed);

        Assert.Equal(VoiceChangerProblem.Memory, _changer.Status.Problem);
        lock (_log)
        {
            Assert.Equal(201, _log.Count);
            Assert.Equal("Voice changer: line 0  ", _log[0]);
        }
    }

    [Fact]
    public async Task ItSpeaksThroughTheAudioEngine()
    {
        await using var bench = new EngineBench();
        await BecomeReadyAsync();
        bench.Engine.SetExternalVoiceTransport(_changer);
        await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External });

        // The bus's clock stands still until each piece is there, so nothing here depends on how fast this PC is.
        var heard = new List<float>();
        for (var tick = 1; tick <= 200; tick++)
        {
            heard.AddRange(bench.Tick(0.4f));
            await WaitUntilAsync(() => bench.Engine.GetStatistics().VoiceBus.BlocksSubmitted / Piece == Helper.Pieces.Length, "A piece is missing.");
            await WaitUntilAsync(() => _changer.IsIdle, "A piece did not come back.");
        }

        Assert.Equal(0.4f * FakeVoiceHelper.Gain, heard[^1], 3);
        var bus = bench.Engine.GetStatistics().VoiceBus;
        Assert.Equal((0L, 0L, 0L), (bus.MissingBlocks, bus.LateBlocks, bus.Stalls));
        Assert.InRange(bus.LatencyMilliseconds, _changer.Delay.TotalMilliseconds, _changer.Delay.TotalMilliseconds + 20);
        bench.Engine.SetExternalVoiceTransport(null);
        await bench.SettleAsync();
    }

    [Fact]
    public async Task NothingSaidWithTheVoiceBeforeOrWhileAnotherIsLoadedIsHeardLater()
    {
        const float Before = 0.8f;
        const float After = 0.4f;
        var helper = new FakeVoiceHelper();
        Next.Enqueue(() => helper);
        await using var bench = new EngineBench();
        await BecomeReadyAsync();
        bench.Engine.SetExternalVoiceTransport(_changer);
        await bench.StartAsync(Configuration with { VoiceSource = VoiceSource.External });
        await UntilHeardAsync(Before * FakeVoiceHelper.Gain, Before);

        // One piece is at work, some of the next is said, and then comes another voice.
        helper.MayChange.Reset();
        helper.MayLoad.Reset();
        var pieces = helper.Pieces.Length;
        await SayUntilAsync(() => helper.Pieces.Length > pieces);
        await SayUntilAsync(() => bench.Engine.GetStatistics().VoiceBus.BlocksSubmitted % Piece == 2);
        _changer.Use(Voice("b"));
        Assert.Equal(VoiceChangerState.Loading, _changer.Status.State);

        // The last sample dies away.
        bench.Tick(Before);
        helper.MayChange.Set();
        await WaitUntilAsync(() => _changer.IsIdle, "The piece did not come back.");
        for (var tick = 0; tick < 2 * Piece; tick++)
        {
            Assert.Equal(0f, TestAudio.Peak(bench.Tick(Before)));
        }

        // The session began at a count of 2, so this is in the middle of a piece again.
        await SayUntilAsync(() => bench.Engine.GetStatistics().VoiceBus.BlocksSubmitted % Piece == 4);
        helper.MayLoad.Set();
        await UntilAsync(VoiceChangerState.Ready);

        Assert.InRange(await UntilHeardAsync(After * FakeVoiceHelper.Gain, After), 0f, (After * FakeVoiceHelper.Gain) + 0.001f);
        bench.Engine.SetExternalVoiceTransport(null);
        await bench.SettleAsync();

        async Task SayUntilAsync(Func<bool> isDone)
        {
            for (var tick = 0; !isDone(); tick++)
            {
                Assert.InRange(tick, 0, 5000);
                bench.Tick(Before);
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
        }

        // Returns the loudest that was heard until then.
        async Task<float> UntilHeardAsync(float wanted, float said)
        {
            var loudest = 0f;
            for (var tick = 0; ; tick++)
            {
                Assert.InRange(tick, 0, 5000);
                var heard = bench.Tick(said);
                loudest = Math.Max(loudest, TestAudio.Peak(heard));
                if (Math.Abs(heard[^1] - wanted) < 0.001f)
                {
                    return loudest;
                }

                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
        }
    }

    [Fact]
    public async Task OneThatDoesNotReadItsSettingsIsEndedAlsoWhenNobodySpeaks()
    {
        ReadsOnlyOnce = true;
        var voice = Voice("a");
        await BecomeReadyAsync(voice);

        _changer.Use(voice with { Pitch = 3 });
        for (var seconds = 0; seconds < 10 && !Helper.Process.IsKilled; seconds++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        await UntilAsync(VoiceChangerState.Failed);
        Assert.Equal(VoiceChangerProblem.NoAnswer, _changer.Status.Problem);
    }

    [Fact]
    public async Task OnceDisposedItDoesNotConnectAnyMore()
    {
        await BecomeReadyAsync();
        _changer.Dispose();

        Assert.Throws<ObjectDisposedException>(Connect);
    }

    private IWorkerProcess Start()
    {
        _helpers.Add(Next.TryDequeue(out var next) ? next() : new());
        return ReadsOnlyOnce ? new DeafProcess(Helper.Process) : Helper.Process;
    }

    private void Log(string line)
    {
        lock (_log)
        {
            _log.Add(line);
        }
    }

    private ChangedVoice Voice(string name, bool index = false)
    {
        var model = Path.Combine(_folder, name + ".pth");
        File.WriteAllText(model, name);
        if (!index)
        {
            return new(model);
        }

        File.WriteAllText(model + ".index", name);
        return new(model, model + ".index");
    }

    private Task UntilAsync(VoiceChangerState state) => WaitUntilAsync(() => _changer.Status.State == state, $"It did not become {state}.");

    private async Task BecomeReadyAsync(ChangedVoice? voice = null)
    {
        _changer.Use(voice ?? Voice("a"));
        await UntilAsync(VoiceChangerState.Ready);
    }

    private ExternalVoiceLink Connect()
    {
        var link = new ExternalVoiceLink(_session, epoch: 0, _changer.Delay, _time);
        _changer.Connect(link);
        return link;
    }

    private void Speak(ExternalVoiceLink link, int blocks, float level)
    {
        var samples = new float[Block];
        Array.Fill(samples, level);
        for (var i = 0; i < blocks; i++, _sequence++)
        {
            var marks = _sequence == 0 ? VoiceBlockMarks.SessionStart : VoiceBlockMarks.None;
            Assert.True(link.TrySubmit(new(VoiceBlockFormat.Version, marks, (uint)_session.Id, _sequence, _sequence * 100_000), samples));
        }
    }

    // Reads one request. Writing another one does not return until it is killed, as with a pipe that is full.
    private sealed class DeafProcess(FakeWorkerProcess process) : MemoryStream, IWorkerProcess
    {
        private readonly ManualResetEventSlim _killed = new();
        private bool _hasRead;

        public Stream Requests => this;

        public Stream Answers => process.Answers;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_hasRead)
            {
                _killed.Wait();
                throw new IOException();
            }

            _hasRead = true;
            process.Requests.Write(buffer);
            process.Requests.Flush();
        }

        public long Share(SafeFileHandle file) => process.Share(file);

        public void Kill()
        {
            process.Kill();
            _killed.Set();
        }

        public int? WaitForExit(TimeSpan limit) => process.WaitForExit(limit);

        protected override void Dispose(bool disposing)
        {
            process.Dispose();
            base.Dispose(disposing);
        }
    }

    private static async Task<List<(VoiceBlockHeader Header, float[] Samples)>> HearAsync(ExternalVoiceLink link, int blocks)
    {
        await WaitUntilAsync(() => link.Output.Count >= blocks, $"Only {link.Output.Count} of {blocks} blocks came back.");
        var heard = new List<(VoiceBlockHeader, float[])>();
        while (link.Output.TryPeek(out var header))
        {
            var samples = new float[Block];
            link.Output.Read(samples);
            heard.Add((header, samples));
        }

        return heard;
    }
}
