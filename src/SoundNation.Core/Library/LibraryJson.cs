using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Library;

/// <summary>
/// How <c>library.json</c> is read and written.
/// </summary>
internal static class LibraryJson
{
    /// <summary>
    /// The size above which a library file is not read. 10,000 sounds take about 4 to 8 MB.
    /// </summary>
    public const long MaxFileBytes = 64L << 20;

    // Comments, trailing commas and numbers in quotes are accepted because people edit files by hand.
    // The relaxed encoder keeps names readable in the file; it is never placed in a web page.
    public static readonly LibraryJsonContext Context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = 32,

        // Of two lists of sounds the second would silently win, and the files of the first be deleted later.
        AllowDuplicateProperties = false,
    });

    public static JsonDocumentStore<LibraryDocument> CreateStore(string filePath, bool readOnly) =>
        new(filePath, Context.LibraryDocument, new()
        {
            CreateDefault = () => new(),
            CreateReset = () => new(),
            // A file that holds only "null" is not an empty library.
            Upgrade = read => read ?? throw new JsonException("The library file holds no library."),
            KeepPreviousCopy = true,
            ReadOnly = readOnly,
            CanSave = document => document.CanBeSavedByThisBuild,
            IsFromNewerBuild = IsFromNewerBuild,
            MaxFileBytes = MaxFileBytes,
        });

    /// <summary>
    /// Gets how large the library file would be.
    /// </summary>
    public static long Measure(LibraryDocument document)
    {
        using var counter = new CountingStream();
        JsonSerializer.Serialize(counter, document, Context.LibraryDocument);
        return counter.Length;
    }

    private static bool IsFromNewerBuild(Stream stream)
    {
        try
        {
            return JsonSerializer.Deserialize(stream, Context.LibraryHeader)?.MinimumWriterVersion > LibraryDocument.CurrentSchemaVersion;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Counts what is written and forgets it.
    private sealed class CountingStream : Stream
    {
        private long _length;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _length;

        public override long Position
        {
            get => _length;
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => _length += count;

        public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>
/// The one part of the file every build can read, whatever a newer build changed in the rest.
/// </summary>
internal sealed record LibraryHeader
{
    public int? MinimumWriterVersion { get; init; }
}

// Source-generated serialization: no reflection, so it is trim- and Native AOT-safe. The options are
// passed in LibraryJson, because the encoder cannot be set by attribute.
[JsonSerializable(typeof(LibraryDocument))]
[JsonSerializable(typeof(LibraryHeader))]
internal sealed partial class LibraryJsonContext : JsonSerializerContext;
