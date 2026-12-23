using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SoundNation.Audio.Tests.Import.Workers;
using SoundNation.Audio.VoiceChanging;
using static SoundNation.Audio.VoiceChanging.VoiceHelperProtocol;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// Does what voice_helper.py does, without an engine: it halves the level of each piece.
/// </summary>
internal sealed class FakeVoiceHelper
{
    public const float Gain = 0.5f;

    private readonly Lock _gate = new();
    private readonly List<Order> _voices = [];
    private readonly List<Order> _settings = [];
    private readonly List<(uint Number, bool Begins)> _pieces = [];

    private readonly Lazy<FakeWorkerProcess> _process;

    public FakeVoiceHelper() => _process = new(() => new(Run));

    /// <summary>Gets the process that it is. It starts when this is first asked for, so set everything else before.</summary>
    public FakeWorkerProcess Process => _process.Value;

    /// <summary>Gets or sets what it says about its start.</summary>
    public string Start { get; init; } = """{"state":"waiting"}""";

    /// <summary>Gets or sets what it says about each voice, given how many it got.</summary>
    public Func<int, string> Load { get; init; } = _ => """{"state":"ready"}""";

    /// <summary>Gets or sets what it does in place of answering a piece.</summary>
    public Action<Stream>? InPlaceOfAPiece { get; init; }

    /// <summary>Gets what holds it up before it says that it has started.</summary>
    public ManualResetEventSlim MayStart { get; } = new(true);

    /// <summary>Gets what holds it up before it says what it thinks of a voice.</summary>
    public ManualResetEventSlim MayLoad { get; } = new(true);

    /// <summary>Gets what holds it up before it answers a piece.</summary>
    public ManualResetEventSlim MayChange { get; } = new(true);

    public Order[] Voices => Copy(_voices);

    public Order[] Settings => Copy(_settings);

    public (uint Number, bool Begins)[] Pieces => Copy(_pieces);

    public static void Answer(Stream answers, Answer kind, ReadOnlySpan<byte> content)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        header[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(header[1..], content.Length);
        answers.Write(header);
        answers.Write(content);
        answers.Flush();
    }

    private T[] Copy<T>(List<T> list)
    {
        lock (_gate)
        {
            return [.. list];
        }
    }

    private void Note<T>(List<T> list, T item)
    {
        lock (_gate)
        {
            list.Add(item);
        }
    }

    private void Run(Stream requests, Stream answers)
    {
        Answer(answers, VoiceHelperProtocol.Answer.Hello, [VoiceHelperProtocol.Version]);
        MayStart.Wait();
        Answer(answers, VoiceHelperProtocol.Answer.State, Encoding.UTF8.GetBytes(Start));
        var header = new byte[HeaderBytes];
        while (requests.ReadAtLeast(header, HeaderBytes, throwOnEndOfStream: false) == HeaderBytes)
        {
            var content = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1))];
            requests.ReadExactly(content);
            switch ((Request)header[0])
            {
                case Request.Voice:
                    Note(_voices, JsonSerializer.Deserialize(content, VoiceHelperJsonContext.Default.Order)!);
                    MayLoad.Wait();
                    Answer(answers, VoiceHelperProtocol.Answer.State, Encoding.UTF8.GetBytes(Load(Voices.Length)));
                    break;
                case Request.Settings:
                    Note(_settings, JsonSerializer.Deserialize(content, VoiceHelperJsonContext.Default.Order)!);
                    break;
                case Request.Piece:
                    Note(_pieces, (BinaryPrimitives.ReadUInt32LittleEndian(content), content[4] != 0));
                    MayChange.Wait();
                    if (InPlaceOfAPiece is not null)
                    {
                        InPlaceOfAPiece(answers);
                        break;
                    }

                    foreach (ref var sample in MemoryMarshal.Cast<byte, float>(content.AsSpan(PieceHeaderBytes)))
                    {
                        sample *= Gain;
                    }

                    BinaryPrimitives.WriteSingleLittleEndian(content.AsSpan(sizeof(uint)), 1.5f);
                    Answer(answers, VoiceHelperProtocol.Answer.Piece, content);
                    break;
            }
        }
    }
}
