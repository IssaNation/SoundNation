using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using SoundNation.Core.Library;

namespace SoundNation.Core.Backups;

/// <summary>
/// The content of one backup: the files byte for byte, or <see langword="null"/> for one that did not exist.
/// </summary>
internal sealed record BackupFile(BackupHeader Header, byte[]? Library, byte[]? Settings)
{
    private const string HeaderName = "backup.json";
    private const string LibraryName = "library.json";
    private const string SettingsName = "settings.json";
    private const int MaxHeaderBytes = 64 * 1024;

    /// <summary>
    /// Reads a backup and checks its files.
    /// </summary>
    /// <param name="path">The backup.</param>
    /// <returns>The backup.</returns>
    /// <exception cref="InvalidDataException">It is damaged, or a newer version made it.</exception>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied.</exception>
    public static BackupFile Read(string path)
    {
        using var archive = Open(path);
        var header = ReadHeader(archive);
        return new(header, ReadChecked(archive, LibraryName, header.LibrarySha256), ReadChecked(archive, SettingsName, header.SettingsSha256));
    }

    /// <summary>
    /// Reads only the description of a backup. The exceptions are those of <see cref="Read"/>.
    /// </summary>
    public static BackupHeader ReadHeader(string path)
    {
        using var archive = Open(path);
        return ReadHeader(archive);
    }

    public void Write(string path)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var header = Header with
            {
                Format = BackupHeader.CurrentFormat,
                LibrarySha256 = Library is null ? null : Hash(Library),
                SettingsSha256 = Settings is null ? null : Hash(Settings),
            };
            Add(HeaderName, JsonSerializer.SerializeToUtf8Bytes(header, BackupJsonContext.Default.BackupHeader));
            Add(LibraryName, Library);
            Add(SettingsName, Settings);

            void Add(string name, byte[]? content)
            {
                if (content is not null)
                {
                    using var target = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
                    target.Write(content);
                }
            }
        }

        // The rename that follows must not reach the disk before the data does.
        stream.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Gets whether two backups hold the same files.
    /// </summary>
    public bool HasSameFiles(BackupFile other) => AreEqual(Library, other.Library) && AreEqual(Settings, other.Settings);

    public static bool AreEqual(byte[]? first, byte[]? second) =>
        first is null || second is null ? first == second : first.AsSpan().SequenceEqual(second);

    private static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // The archive closes the file.
    private static ZipArchive Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            return new(stream, ZipArchiveMode.Read);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static BackupHeader ReadHeader(ZipArchive archive)
    {
        var content = ReadEntry(archive, HeaderName, MaxHeaderBytes) ?? throw new InvalidDataException("This is no backup.");
        try
        {
            return JsonSerializer.Deserialize(content, BackupJsonContext.Default.BackupHeader) is { Format: >= 1 and <= BackupHeader.CurrentFormat } header
                ? header
                : throw new InvalidDataException("The backup has a format this version does not know.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The backup's description cannot be read.", exception);
        }
    }

    // A file that is missing must be missing in the description too.
    private static byte[]? ReadChecked(ZipArchive archive, string name, string? sha256)
    {
        var content = ReadEntry(archive, name, LibraryJson.MaxFileBytes);
        return (content is null ? null : Hash(content)) == sha256 ? content : throw new InvalidDataException("A file in the backup is damaged.");
    }

    private static byte[]? ReadEntry(ZipArchive archive, string name, long maxBytes)
    {
        if (archive.GetEntry(name) is not { } entry)
        {
            return null;
        }

        using var source = entry.Open();
        using var content = new MemoryStream();
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            content.Write(buffer, 0, read);
            if (content.Length > maxBytes)
            {
                throw new InvalidDataException("A file in the backup is too large.");
            }
        }

        return content.ToArray();
    }
}
