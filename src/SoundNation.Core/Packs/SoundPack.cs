using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using SoundNation.Core.Library;

namespace SoundNation.Core.Packs;

/// <summary>
/// A sound pack that was opened for importing: a ZIP file with sounds, their pictures and a <c>pack.json</c>.
/// docs/pack-format.md describes it.
/// </summary>
/// <remarks>
/// <para>A pack can come from a stranger. Its outline is checked here before <see cref="ZipArchive"/> sees it, what is
/// unpacked is counted rather than believed, only files that <c>pack.json</c> names are read, and no name from the pack
/// ever becomes the name of a file.</para>
/// <para>The file stays open, and nobody else can write to it, until this is disposed. So what the user was shown is
/// what is imported. Members cannot be used from two threads at once.</para>
/// </remarks>
public sealed class SoundPack : IDisposable
{
    /// <summary>The extension of a pack file, with its dot.</summary>
    public const string Extension = ".snpack";

    internal const string ManifestName = "pack.json";

    private const int MaxDescriptionLength = 1000;
    private const int EndRecordBytes = 22;
    private const int Zip64LocatorBytes = 20;
    private const uint EndRecordSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;

    private readonly FileStream _file;
    private readonly ZipArchive _archive;
    private readonly PackLimits _limits;
    private long _unpackedBytes;

    private SoundPack(FileStream file, ZipArchive archive, PackLimits limits)
    {
        _file = file;
        _archive = archive;
        _limits = limits;
        FileBytes = file.Length;
    }

    /// <summary>Gets the name, or an empty text if the pack has none.</summary>
    public string Name { get; private set; } = "";

    /// <summary>Gets who made the pack, as they wrote it, or <see langword="null"/>.</summary>
    public string? Author { get; private set; }

    /// <summary>Gets the licence of the sounds, as the maker wrote it, or <see langword="null"/>.</summary>
    public string? License { get; private set; }

    /// <summary>Gets the maker's description, or <see langword="null"/>.</summary>
    public string? Description { get; private set; }

    /// <summary>Gets the sounds, in their order. They have no ID yet, and nothing in their files was checked.</summary>
    public ImmutableArray<Sound> Sounds { get; private set; } = [];

    /// <summary>Gets the size of the pack file.</summary>
    public long FileBytes { get; }

    internal TimeSpan MaxDuration => _limits.MaxDuration;

    /// <summary>
    /// Opens a pack and reads what is in it. No sound is unpacked yet.
    /// </summary>
    /// <param name="path">The pack file.</param>
    /// <param name="cancellationToken">Cancels opening.</param>
    /// <returns>The pack. Dispose it to close the file.</returns>
    /// <exception cref="PackException">The file is no pack, or one that is refused.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file was denied.</exception>
    public static Task<SoundPack> OpenAsync(string path, CancellationToken cancellationToken = default) =>
        OpenAsync(path, PackLimits.Default, cancellationToken);

    internal static Task<SoundPack> OpenAsync(string path, PackLimits limits, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // ZipArchive reads the list of files without waiting, so not on the caller's thread.
        return Task.Run(() => OpenCoreAsync(path, limits, cancellationToken), cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _archive.Dispose();
        _file.Dispose();
    }

    /// <summary>
    /// Opens one of the sounds' files. Reading more than <c>pack.json</c> promised fails.
    /// </summary>
    internal Stream OpenMedia(SoundMedia media) => new CountedStream(this, OpenEntry(MediaName(media)), media.ByteLength);

    /// <summary>
    /// Reads one of the sounds' pictures. It has the right hash and starts like a small PNG file, but was not decoded.
    /// </summary>
    internal async Task<byte[]> ReadImageAsync(SoundImage image, CancellationToken cancellationToken)
    {
        var content = await ReadAllAsync(ImageName(image), ImageStore.MaxBytes, PackProblem.Damaged, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(SHA256.HashData(content)) == image.Sha256 && PackPicture.IsAllowed(content)
            ? content
            : throw Damaged("A picture has the wrong content.");
    }

    internal static PackException Damaged(string detail, Exception? inner = null) => new(PackProblem.Damaged, detail, inner);

    internal static string MediaName(SoundMedia media) => "Media/" + media.FileName;

    internal static string ImageName(SoundImage image) => "Images/" + image.FileName;

    /// <summary>
    /// Cleans a text about the pack, or gets <see langword="null"/> if nothing is left of it.
    /// </summary>
    internal static string? CleanText(string? text, int maxLength = LibraryNames.MaxLength) =>
        LibraryNames.Clean(text?.ReplaceLineEndings(" "), maxLength) is { Length: > 0 } cleaned ? cleaned : null;

    internal static string? CleanDescription(string? text) => CleanText(text, MaxDescriptionLength);

    private static async Task<SoundPack> OpenCoreAsync(string path, PackLimits limits, CancellationToken cancellationToken)
    {
        // Not shared for writing, so nothing can change between the checks and the import.
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous);
        SoundPack? pack = null;
        try
        {
            CheckOutline(file, limits);
            pack = new(file, OpenArchive(file), limits);
            await pack.ReadManifestAsync(cancellationToken).ConfigureAwait(false);
            return pack;
        }
        catch
        {
            pack?.Dispose();
            await file.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // ZipArchive reads the whole list of files into memory, however long it is. The record at the end of the file tells
    // where the list is and how much there is of it.
    private static void CheckOutline(FileStream file, PackLimits limits)
    {
        if (file.Length > limits.MaxFileBytes)
        {
            throw new PackException(PackProblem.TooLarge, "The file is too large.");
        }

        if (file.Length < EndRecordBytes)
        {
            throw new PackException(PackProblem.NotAPack, "The file is too short.");
        }

        Span<byte> tail = stackalloc byte[Zip64LocatorBytes + EndRecordBytes];
        tail = tail[..(int)Math.Min(tail.Length, file.Length)];
        file.Position = file.Length - tail.Length;
        file.ReadExactly(tail);
        var record = tail[^EndRecordBytes..];

        // A ZIP file may end with a comment. No pack does: the record would have to be searched, and two programs could
        // find two different ones.
        if (BinaryPrimitives.ReadUInt32LittleEndian(record) != EndRecordSignature)
        {
            throw new PackException(PackProblem.NotAPack, "The file does not end like a ZIP file without a comment.");
        }

        var disks = BinaryPrimitives.ReadUInt32LittleEndian(record[4..]);
        var entriesHere = BinaryPrimitives.ReadUInt16LittleEndian(record[8..]);
        var entries = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
        var directoryBytes = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
        var directoryStart = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
        var commentBytes = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]);
        if (entries > limits.MaxEntries || directoryBytes > limits.MaxDirectoryBytes)
        {
            throw new PackException(PackProblem.TooLarge, "The list of files is too long.");
        }

        // A ZIP64 file has its own record between the list and this one, so the list does not end here.
        if (disks != 0 || entriesHere != entries || commentBytes != 0
            || directoryStart + (long)directoryBytes != file.Length - EndRecordBytes
            || (tail.Length > EndRecordBytes && BinaryPrimitives.ReadUInt32LittleEndian(tail) == Zip64LocatorSignature))
        {
            throw Damaged("The end record of the ZIP file is not that of a pack.");
        }

        file.Position = 0;
    }

    private static ZipArchive OpenArchive(FileStream file)
    {
        ZipArchive? archive = null;
        try
        {
            archive = new(file, ZipArchiveMode.Read, leaveOpen: true);

            // Of two files with one name, the user could be shown the one and get the other.
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return archive.Entries.All(entry => names.Add(entry.FullName.Replace('\\', '/')))
                ? archive
                : throw Damaged("Two files in the ZIP file have the same name.");
        }
        catch (InvalidDataException exception)
        {
            archive?.Dispose();
            throw Damaged("The ZIP file cannot be read.", exception);
        }
        catch
        {
            archive?.Dispose();
            throw;
        }
    }

    private async Task ReadManifestAsync(CancellationToken cancellationToken)
    {
        if (_archive.GetEntry(ManifestName) is null)
        {
            throw new PackException(PackProblem.NotAPack, "The ZIP file has no pack.json.");
        }

        var json = await ReadAllAsync(ManifestName, _limits.MaxManifestBytes, PackProblem.TooLarge, cancellationToken).ConfigureAwait(false);
        var manifest = Parse(json, _limits);
        if (manifest.Sounds.IsDefaultOrEmpty)
        {
            throw Damaged("The pack has no sounds.");
        }

        Name = CleanText(manifest.Name) ?? "";
        Author = CleanText(manifest.Author);
        License = CleanText(manifest.License);
        Description = CleanDescription(manifest.Description);
        Sounds = [.. manifest.Sounds.Select(sound => sound?.ToSound() ?? throw Damaged("A sound in the list is null."))];
        CheckFiles();
    }

    private static PackManifest Parse(byte[] json, PackLimits limits)
    {
        try
        {
            var header = JsonSerializer.Deserialize(json, PackJsonContext.Strict.PackHeader);
            if (header?.Format != PackManifest.FormatName)
            {
                throw new PackException(PackProblem.NotAPack, "pack.json is not that of a sound pack.");
            }

            return header.Version switch
            {
                > PackManifest.CurrentVersion => throw new PackException(PackProblem.NewerVersion, "The pack has a newer version."),
                < 1 => throw Damaged("The pack has no version."),
                _ => ParseManifest(json, limits),
            };
        }
        catch (JsonException exception)
        {
            throw Damaged("pack.json cannot be read.", exception);
        }
    }

    private static PackManifest ParseManifest(byte[] json, PackLimits limits)
    {
        // First without making an object of anything: millions of empty sounds fit into the allowed bytes. This also finds
        // a key that appears twice but is not one of the manifest's, which the serializer does not.
        using (var outline = JsonDocument.Parse(json, new() { AllowDuplicateProperties = false, MaxDepth = PackJsonContext.MaxDepth }))
        {
            if (outline.RootElement.TryGetProperty("sounds"u8, out var sounds)
                && sounds.ValueKind == JsonValueKind.Array
                && sounds.GetArrayLength() > limits.MaxSounds)
            {
                throw new PackException(PackProblem.TooLarge, "The pack has too many sounds.");
            }
        }

        return JsonSerializer.Deserialize(json, PackJsonContext.Strict.PackManifest)!;
    }

    // Everything that can be known without unpacking a sound, so that a pack that is refused is refused at once.
    private void CheckFiles()
    {
        var lengths = new Dictionary<string, long>(StringComparer.Ordinal);
        var total = 0L;
        foreach (var sound in Sounds)
        {
            // Only a checked hash and a known extension make up a name, so it cannot point anywhere else.
            if (sound.Media is not { IsValid: true } media || sound.Image is { IsValid: false })
            {
                throw Damaged("A sound names a file no pack can hold.");
            }

            if (lengths.TryGetValue(media.FileName, out var length))
            {
                if (length != media.ByteLength)
                {
                    throw Damaged("Two sounds disagree about their file.");
                }
            }
            else
            {
                // One after the other, because the sum of two lengths from the pack could overflow.
                if (media.ByteLength > _limits.MaxTotalBytes - total)
                {
                    throw new PackException(PackProblem.TooLarge, "The sounds are too large.");
                }

                total += media.ByteLength;
                lengths.Add(media.FileName, media.ByteLength);
            }

            // GetEntry finds only exactly this name.
            if (_archive.GetEntry(MediaName(media)) is null || (sound.Image is { } image && _archive.GetEntry(ImageName(image)) is null))
            {
                throw Damaged("A file that pack.json names is missing.");
            }
        }
    }

    private Stream OpenEntry(string name)
    {
        try
        {
            return _archive.GetEntry(name)!.Open();
        }
        catch (InvalidDataException exception)
        {
            throw Damaged("A file in the ZIP file cannot be read.", exception);
        }
    }

    private async Task<byte[]> ReadAllAsync(string name, int maxBytes, PackProblem tooLarge, CancellationToken cancellationToken)
    {
        var stream = new CountedStream(this, OpenEntry(name), maxBytes) { TooLong = tooLarge };
        await using (stream.ConfigureAwait(false))
        {
            using var content = new MemoryStream();
            await stream.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
            return content.ToArray();
        }
    }

    // What a file in a ZIP file says about its length may be a lie, so the bytes that come out are counted. Seeking and
    // writing are not needed.
    private sealed class CountedStream(SoundPack pack, Stream inner, long maxBytes) : Stream
    {
        private long _bytes;

        public PackProblem TooLong { get; init; } = PackProblem.Damaged;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _bytes;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            try
            {
                return Count(inner.Read(buffer));
            }
            catch (InvalidDataException exception)
            {
                throw Damaged("A file in the ZIP file cannot be unpacked.", exception);
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                return Count(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));
            }
            catch (InvalidDataException exception)
            {
                throw Damaged("A file in the ZIP file cannot be unpacked.", exception);
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Count(int read)
        {
            _bytes += read;
            pack._unpackedBytes += read;
            if (_bytes > maxBytes)
            {
                throw new PackException(TooLong, "A file in the pack is longer than it may be.");
            }

            return pack._unpackedBytes <= pack._limits.MaxTotalBytes
                ? read
                : throw new PackException(PackProblem.TooLarge, "The pack unpacks to too much.");
        }
    }
}
