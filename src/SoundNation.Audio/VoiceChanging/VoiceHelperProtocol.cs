using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace SoundNation.Audio.VoiceChanging;

/// <summary>
/// What the app and voice_helper.py say to each other. A message is one byte for its kind, four for the length of the rest, and the rest.
/// </summary>
/// <remarks>The helper can have been taken over by the voice that it reads, so its messages have the smallest limits that work.</remarks>
internal static class VoiceHelperProtocol
{
    /// <summary>Grows with each change here. The helper has the same number.</summary>
    public const byte Version = 1;

    public const int HeaderBytes = 5;

    /// <summary>The number of a piece, and whether it begins anew or how long it took. Its samples follow.</summary>
    public const int PieceHeaderBytes = 8;

    private const int BlockBytes = VoiceBlockFormat.FrameCount * sizeof(float);

    // Its texts have 300 letters at most, and its lines 2000.
    private const int MaxTextBytes = 8192;

    /// <summary>To the helper.</summary>
    public enum Request : byte
    {
        Voice = 1,
        Settings = 2,
        Piece = 3,
    }

    /// <summary>From the helper.</summary>
    public enum Answer : byte
    {
        Hello = 1,
        State = 2,
        Piece = 3,
        Log = 4,
    }

    /// <summary>Gets the length that the rest of an answer may have.</summary>
    public static (int Min, int Max) Lengths(Answer kind, int pieceBlocks) => kind switch
    {
        Answer.Hello => (1, 1),
        Answer.State or Answer.Log => (1, MaxTextBytes),
        Answer.Piece => (PieceHeaderBytes + (pieceBlocks * BlockBytes), PieceHeaderBytes + (pieceBlocks * BlockBytes)),
        _ => (0, -1),
    };

    /// <summary>Makes a message with room for its content.</summary>
    public static byte[] Create(Request kind, int length)
    {
        var message = new byte[HeaderBytes + length];
        message[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(1), length);
        return message;
    }

    /// <summary>
    /// A voice, or only its settings. The two files are handles in the helper, and an index of 0 is none.
    /// </summary>
    public sealed record Order(
        long Model,
        long Index,
        double Pitch,
        double Formant,
        double IndexRate,
        double VolumeRate,
        int Piece,
        int Crossfade,
        int History);

    /// <summary>What the helper is doing.</summary>
    public sealed record State([property: JsonPropertyName("state")] string? Name, string? Code, string? Detail);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VoiceHelperProtocol.Order))]
[JsonSerializable(typeof(VoiceHelperProtocol.State))]
internal sealed partial class VoiceHelperJsonContext : JsonSerializerContext;
