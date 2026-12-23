using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SoundNation.Core.Workers;
using static SoundNation.Audio.VoiceChanging.VoiceHelperProtocol;

namespace SoundNation.Audio.VoiceChanging;

/// <summary>
/// Changes the voice with the RVC engine, which runs in a process of its own (voice_helper.py).
/// </summary>
/// <remarks>
/// <para>
/// The process lives from <see cref="Use"/> to <see cref="Stop"/>, however often the audio engine connects meanwhile, because it takes
/// seconds to start. Give this to the audio engine when it is <see cref="VoiceChangerState.Ready"/>. Whatever is said before
/// that, or while another voice is loaded, is not heard.
/// </para>
/// <para>All members can be called from any thread, and none of them waits for the process, except <see cref="Dispose"/>.</para>
/// </remarks>
public sealed class VoiceChanger : IExternalVoiceTransport, IDisposable
{
    /// <summary>The most memory that the process may use. A large index is 2 GB, and the engine itself needs 4.</summary>
    public const long MemoryBytes = 16L << 30;

    // One is at work and one waits. If the engine is further behind, what it gives back would come too late.
    private const int MaxPieces = 2;

    // How often it is looked whether the process still does something, and how many times nothing may have happened. The PC may
    // have slept in between, so this counts how often it looked and not the time.
    private const int MaxStartLooks = 120;
    private const int MaxLoadLooks = 60;
    private const int MaxPieceLooks = 3;

    // The engine may print for every piece.
    private const int MaxLogLines = 200;

    private static readonly TimeSpan WatchTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan EndTime = TimeSpan.FromSeconds(2);

    private readonly Func<IWorkerProcess> _start;
    private readonly VoiceChangerTiming _timing;
    private readonly Action<string> _log;
    private readonly TimeProvider _time;
    private readonly ITimer _watch;

    // Guards everything below. It is not held while anything is written to the process or read from it.
    private readonly Lock _gate = new();
    private readonly Queue<Piece> _pieces = [];
    private ChangedVoice? _voice;
    private Run? _run;
    private Pump? _pump;
    private uint _nextNumber;
    private long _piecesLeftOut;
    private bool _disposed;

    private VoiceChangerStatus _status = new(VoiceChangerState.Off);

    /// <summary>
    /// Creates it. It starts nothing yet.
    /// </summary>
    /// <param name="start">Starts the process.</param>
    /// <param name="timing">How long the pieces are.</param>
    /// <param name="log">Called with a line for each notable event.</param>
    /// <param name="time">The clock; the system's unless given.</param>
    public VoiceChanger(Func<IWorkerProcess> start, VoiceChangerTiming? timing = null, Action<string>? log = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        _start = start;
        _timing = timing ?? new();
        ArgumentOutOfRangeException.ThrowIfLessThan(_timing.Piece, 1, nameof(timing));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_timing.Piece, 50, nameof(timing));
        _log = log ?? (_ => { });
        _time = time ?? TimeProvider.System;
        _watch = _time.CreateTimer(_ => Watch(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Occurs after <see cref="Status"/> has changed, on any thread.</summary>
    public event Action? StatusChanged;

    /// <summary>Gets what it is doing.</summary>
    public VoiceChangerStatus Status => Volatile.Read(ref _status);

    /// <inheritdoc/>
    public TimeSpan Delay => _timing.Delay;

    /// <summary>Gets how many pieces were never heard because the engine was not ready or too slow.</summary>
    public long PiecesLeftOut => Volatile.Read(ref _piecesLeftOut);

    /// <summary>Gets a value indicating whether every piece that the process got has come back, for tests.</summary>
    internal bool IsIdle
    {
        get
        {
            lock (_gate)
            {
                return _pieces.Count == 0;
            }
        }
    }

    /// <summary>Gets or sets what is told how long each piece took: in the engine, and with the way there and back. For the Lab.</summary>
    internal Action<TimeSpan, TimeSpan>? PieceChanged { get; set; }

    /// <summary>
    /// Gets the arguments that start the helper with the engine's Python. The handles of its pipes follow them.
    /// </summary>
    /// <param name="helper">The full path of voice_helper.py.</param>
    /// <param name="engine">The full path of the engine's folder.</param>
    /// <returns>The arguments.</returns>
    public static string Arguments(string helper, string engine) => $"-I -B \"{helper}\" \"{Path.TrimEndingDirectorySeparator(engine)}\"";

    /// <summary>
    /// Speaks with this voice from now on. Starts the engine if it does not run.
    /// </summary>
    /// <param name="voice">The voice. If only its settings differ from those of the last one, it goes on without a pause.</param>
    public void Use(ChangedVoice voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _voice = voice;
            if (_run is null)
            {
                _run = new();
                new Thread(state => Work((Run)state!)) { IsBackground = true, Name = "Voice changer" }.Start(_run);
                _watch.Change(WatchTime, WatchTime);
                SetStatus(new(VoiceChangerState.Starting));
            }
            else
            {
                if (_run.Stage == Stage.Refused)
                {
                    // It may work this time, for example because the file is back.
                    _run.Voice = null;
                }

                SendWhatIsWanted(_run);
            }
        }

        StatusChanged?.Invoke();
    }

    /// <summary>
    /// Ends the engine, which gives back the memory of the graphics card.
    /// </summary>
    public void Stop()
    {
        lock (_gate)
        {
            _voice = null;
            _run?.Process?.Kill();
            End(new(VoiceChangerState.Off));
        }

        StatusChanged?.Invoke();
    }

    /// <summary>Ends the engine and waits until it is gone, so that its files are free.</summary>
    public void Dispose()
    {
        Run? run;
        lock (_gate)
        {
            run = _run;
            _disposed = true;
        }

        Stop();
        Disconnect();
        _watch.Dispose();
        run?.Ended.Wait(EndTime);
    }

    /// <inheritdoc/>
    public void Connect(IExternalVoiceLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _pump = new(this, link);
            _pump.Start();
            ReportHealth();
        }
    }

    /// <inheritdoc/>
    public void Disconnect()
    {
        Pump? pump;
        lock (_gate)
        {
            pump = _pump;
            _pump = null;
        }

        pump?.Dispose();
    }

    private static VoiceChangerProblem ProblemOf(string? code) => code switch
    {
        "graphics-card" => VoiceChangerProblem.GraphicsCard,
        "memory" => VoiceChangerProblem.Memory,
        "voice" => VoiceChangerProblem.Voice,
        "index" => VoiceChangerProblem.Index,
        _ => VoiceChangerProblem.Engine,
    };

    // One line of printable text, whatever the process sent.
    private static string Clean(string? text) => string.Concat((text ?? "").Select(letter => char.IsControl(letter) ? ' ' : letter));

    private static VoiceChangerStatus BadAnswer() => new(VoiceChangerState.Failed, VoiceChangerProblem.Engine, "It gave an answer that makes no sense.");

    // The life of one process, on a thread of its own.
    private void Work(Run run)
    {
        VoiceChangerStatus end;
        IWorkerProcess? process = null;
        try
        {
            process = _start();
            lock (_gate)
            {
                run.Process = process;
                if (_run != run)
                {
                    process.Kill();
                }
            }

            end = Read(run, process.Answers);
        }
        catch (Exception exception) when (process is null)
        {
            end = new(VoiceChangerState.Failed, VoiceChangerProblem.Engine, $"It did not start: {exception.Message}");
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            var code = process!.WaitForExit(EndTime);
            end = new(
                VoiceChangerState.Failed,
                VoiceChangerProblem.Engine,
                code is null ? "It broke off." : string.Create(CultureInfo.InvariantCulture, $"It ended with 0x{code:X8}."));
        }

        process?.Dispose();
        lock (_gate)
        {
            // Unless it was ended here.
            if (_run == run)
            {
                if (run.IsStuck)
                {
                    end = new(VoiceChangerState.Failed, VoiceChangerProblem.NoAnswer, "It did not answer any more.");
                }

                _log($"The voice changer failed. {end.Detail}");
                End(end);
            }
        }

        run.Ended.Set();
        StatusChanged?.Invoke();
    }

    // Reads what the process says until it fails. Its end is an EndOfStreamException.
    private VoiceChangerStatus Read(Run run, Stream answers)
    {
        var header = new byte[HeaderBytes];
        var content = new byte[Lengths(Answer.Piece, _timing.Piece).Max];
        var lines = 0;
        while (true)
        {
            answers.ReadExactly(header);
            var kind = (Answer)header[0];
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
            var (min, max) = Lengths(kind, _timing.Piece);
            if (length < min || length > max)
            {
                return BadAnswer();
            }

            if (content.Length < length)
            {
                content = new byte[length];
            }

            var message = content.AsSpan(0, length);
            answers.ReadExactly(message);
            switch (kind)
            {
                case Answer.Hello when message[0] == VoiceHelperProtocol.Version:
                    break;

                case Answer.State:
                    if (ReadState(run, message) is { } failure)
                    {
                        return failure;
                    }

                    break;

                case Answer.Piece:
                    if (!TakePiece(run, message))
                    {
                        return BadAnswer();
                    }

                    break;

                case Answer.Log:
                    if (++lines <= MaxLogLines)
                    {
                        _log($"Voice changer: {Clean(Encoding.UTF8.GetString(message))}");
                    }

                    break;

                default:
                    return BadAnswer();
            }
        }
    }

    // Returns why the process has failed, if it has.
    private VoiceChangerStatus? ReadState(Run run, ReadOnlySpan<byte> message)
    {
        State? state;
        try
        {
            state = JsonSerializer.Deserialize(message, VoiceHelperJsonContext.Default.State);
        }
        catch (JsonException)
        {
            return BadAnswer();
        }

        var problem = new VoiceChangerStatus(VoiceChangerState.Failed, ProblemOf(state?.Code), Clean(state?.Detail));
        lock (_gate)
        {
            if (_run != run)
            {
                return problem;
            }

            switch (state?.Name, run.Stage)
            {
                case ("waiting", Stage.Starting):
                    run.Stage = Stage.Waiting;
                    break;
                case ("ready", Stage.Loading):
                    run.Stage = Stage.Ready;
                    SetStatus(new(VoiceChangerState.Ready));
                    break;
                case ("refused", Stage.Loading):
                    Refuse(run, problem);
                    break;
                case ("failed", _):
                    return problem;
                default:
                    return BadAnswer();
            }

            run.Looks = 0;
            SendWhatIsWanted(run);
        }

        StatusChanged?.Invoke();
        return null;
    }

    // Under _gate. Another voice may be wanted by now than the one the process has.
    private void SendWhatIsWanted(Run run)
    {
        if (run.IsSending || run.Stage is Stage.Starting or Stage.Loading || _voice is not { } voice || voice == run.Voice)
        {
            return;
        }

        var onlySettings = run.Stage == Stage.Ready && voice.HasTheFilesOf(run.Voice);
        run.Voice = voice;
        run.IsSending = true;
        if (!onlySettings)
        {
            run.Stage = Stage.Loading;
            run.Looks = 0;
            SetStatus(new(VoiceChangerState.Loading));
        }

        // Opening the files can take a while, and whoever called should not wait for that.
        _ = Task.Run(() =>
        {
            var problem = Send(run, voice, onlySettings);
            lock (_gate)
            {
                run.IsSending = false;
                if (_run != run)
                {
                    return;
                }

                if (problem is not null)
                {
                    Refuse(run, problem);
                }

                SendWhatIsWanted(run);
            }

            StatusChanged?.Invoke();
        });
    }

    // Under _gate.
    private void Refuse(Run run, VoiceChangerStatus problem)
    {
        _log($"The voice cannot be used. {problem.Detail}");
        run.Stage = Stage.Refused;
        SetStatus(problem);
    }

    // Returns why the process did not get it, if that is not the process's fault.
    private VoiceChangerStatus? Send(Run run, ChangedVoice voice, bool onlySettings)
    {
        try
        {
            var order = new Order(0, 0, voice.Pitch, voice.Formant, voice.IndexRate, voice.VolumeRate, _timing.Piece, _timing.Crossfade, _timing.History);
            if (!onlySettings)
            {
                // Both are open before the process gets either, because it could not know that it has to close the first one.
                using var model = File.OpenHandle(voice.Model);
                using var index = voice.Index is null ? null : File.OpenHandle(voice.Index);
                order = order with { Model = run.Process!.Share(model), Index = index is null ? 0 : run.Process.Share(index) };
            }

            var content = JsonSerializer.SerializeToUtf8Bytes(order, VoiceHelperJsonContext.Default.Order);
            var message = Create(onlySettings ? Request.Settings : Request.Voice, content.Length);
            content.CopyTo(message, HeaderBytes);
            Write(run, message);
        }
        catch (Exception exception) when (exception is Win32Exception or ObjectDisposedException)
        {
            // The process has ended. Its thread notices that too.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(VoiceChangerState.Failed, VoiceChangerProblem.FileUnreadable, exception.Message);
        }

        return null;
    }

    private static void Write(Run run, byte[] message)
    {
        try
        {
            lock (run.Writing)
            {
                run.Process!.Requests.Write(message);
                run.Process.Requests.Flush();
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The process has ended. Its thread notices that too.
        }
    }

    // On the pump's thread. Returns whether the process gets the piece.
    private bool SendPiece(Pump pump, VoiceBlockHeader[] headers, ReadOnlySpan<float> samples, bool begins)
    {
        Run run;
        Piece piece;
        lock (_gate)
        {
            if (_pump != pump || _run is not { Stage: Stage.Ready } ready || _pieces.Count >= MaxPieces)
            {
                Volatile.Write(ref _piecesLeftOut, _piecesLeftOut + 1);
                return false;
            }

            run = ready;
            piece = new(_nextNumber++, pump, headers, _time.GetTimestamp());
            _pieces.Enqueue(piece);
        }

        var message = Create(Request.Piece, PieceHeaderBytes + (samples.Length * sizeof(float)));
        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(HeaderBytes), piece.Number);
        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(HeaderBytes + sizeof(uint)), begins ? 1u : 0u);
        MemoryMarshal.AsBytes(samples).CopyTo(message.AsSpan(HeaderBytes + PieceHeaderBytes));
        Write(run, message);
        return true;
    }

    // Returns false if the process was not asked for this piece.
    private bool TakePiece(Run run, ReadOnlySpan<byte> message)
    {
        var number = BinaryPrimitives.ReadUInt32LittleEndian(message);
        var milliseconds = BinaryPrimitives.ReadSingleLittleEndian(message[sizeof(uint)..]);
        var samples = MemoryMarshal.Cast<byte, float>(message[PieceHeaderBytes..]);
        Piece? piece;
        lock (_gate)
        {
            if (_run != run)
            {
                return true;
            }

            if (!_pieces.TryDequeue(out piece) || piece.Number != number)
            {
                return false;
            }

            run.Looks = 0;
            if (piece.Pump == _pump)
            {
                // Under the lock, so that the link is not used any more after a Disconnect. It never waits.
                for (var i = 0; i < piece.Headers.Length; i++)
                {
                    _pump.Link.TryWriteOutput(piece.Headers[i], samples.Slice(i * VoiceBlockFormat.FrameCount, VoiceBlockFormat.FrameCount));
                }
            }
        }

        PieceChanged?.Invoke(TimeSpan.FromMilliseconds(float.IsFinite(milliseconds) ? milliseconds : 0), _time.GetElapsedTime(piece.SentAt));
        return true;
    }

    private void Watch()
    {
        lock (_gate)
        {
            if (_run is not { } run)
            {
                return;
            }

            var limit = run.Stage switch
            {
                Stage.Starting => MaxStartLooks,
                Stage.Loading => MaxLoadLooks,
                Stage.Ready when _pieces.Count > 0 || run.IsSending => MaxPieceLooks,
                _ => int.MaxValue,
            };
            run.Looks = limit == int.MaxValue ? 0 : run.Looks + 1;
            if (run.Looks > limit)
            {
                run.IsStuck = true;
                run.Process?.Kill();
            }
        }
    }

    // Under _gate.
    private void End(VoiceChangerStatus status)
    {
        _run = null;
        _pieces.Clear();
        if (!_disposed)
        {
            _watch.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        SetStatus(status);
    }

    // Under _gate. StatusChanged comes after it was left.
    private void SetStatus(VoiceChangerStatus status)
    {
        Volatile.Write(ref _status, status);
        if (status.State is VoiceChangerState.Loading or VoiceChangerState.Ready)
        {
            // Nothing is heard of what the voice before said last, nor of what was said while this one was loaded.
            _pump?.Link.BeginSession();
        }

        ReportHealth();
    }

    // Under _gate.
    private void ReportHealth() => _pump?.Link.ReportHealth(
        _status.State switch
        {
            VoiceChangerState.Ready => ExternalSourceHealth.Ready,
            VoiceChangerState.Starting or VoiceChangerState.Loading => ExternalSourceHealth.Starting,
            _ => ExternalSourceHealth.Failed,
        },
        _status.Detail);

    private enum Stage
    {
        Starting,
        Waiting,
        Loading,
        Ready,
        Refused,
    }

    // One process from its start to its end. Under _gate, except Writing and Ended.
    private sealed class Run
    {
        public IWorkerProcess? Process { get; set; }

        public Stage Stage { get; set; }

        // The voice that it was given last.
        public ChangedVoice? Voice { get; set; }

        public bool IsSending { get; set; }

        // How often it was looked at since it last did something.
        public int Looks { get; set; }

        public bool IsStuck { get; set; }

        public Lock Writing { get; } = new();

        public ManualResetEventSlim Ended { get; } = new();
    }

    private sealed record Piece(uint Number, Pump Pump, VoiceBlockHeader[] Headers, long SentAt);

    // Collects the blocks from one start of the audio engine's side into pieces, on a thread of its own.
    private sealed class Pump(VoiceChanger owner, IExternalVoiceLink link) : IDisposable
    {
        private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(1);

        private readonly ManualResetEvent _stop = new(false);
        private readonly float[] _block = new float[VoiceBlockFormat.FrameCount];
        private readonly float[] _samples = new float[owner._timing.Piece * VoiceBlockFormat.FrameCount];
        private VoiceBlockHeader[] _headers = new VoiceBlockHeader[owner._timing.Piece];
        private int _fill;
        private bool _begins = true;
        private uint _session;
        private long _nextSequence;
        private Thread? _thread;

        public IExternalVoiceLink Link => link;

        public void Start()
        {
            _thread = new(Collect) { IsBackground = true, Name = "Voice changer input", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        public void Dispose()
        {
            _stop.Set();
            if (_thread?.Join(StopTime) != false)
            {
                _stop.Dispose();
            }
        }

        private void Collect()
        {
            WaitHandle[] handles = [_stop, link.InputAvailable];
            while (WaitHandle.WaitAny(handles) != 0)
            {
                while (!_stop.WaitOne(0) && link.TryReadInput(out var header, _block))
                {
                    Add(header);
                }
            }
        }

        private void Add(in VoiceBlockHeader header)
        {
            if (header.Marks != VoiceBlockMarks.None || header.Session != _session || header.Sequence != _nextSequence)
            {
                // What does not follow on from the blocks before it must not be mixed with them either.
                _fill = 0;
                _begins = true;
            }

            _session = header.Session;
            _nextSequence = header.Sequence + 1;
            _block.CopyTo(_samples.AsSpan(_fill * VoiceBlockFormat.FrameCount));
            _headers[_fill++] = header;
            if (_fill < _headers.Length)
            {
                return;
            }

            _fill = 0;
            if (_begins)
            {
                // The process forgets what was before, so the voice bus can begin here, also when the start of the
                // session came while the process was not ready.
                _headers[0] = _headers[0] with { Marks = _headers[0].Marks | VoiceBlockMarks.SessionStart };
            }

            if (owner.SendPiece(this, _headers, _samples, _begins))
            {
                _headers = new VoiceBlockHeader[_headers.Length];
                _begins = false;
            }
            else
            {
                _begins = true;
            }
        }
    }
}
