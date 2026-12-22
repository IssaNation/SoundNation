using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using SoundNation.Core.Library;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Packs;

/// <summary>
/// Sounds of the library that are to be written to a pack.
/// </summary>
public sealed class PackExport
{
    private readonly SoundLibrary _library;
    private readonly PackLimits _limits;

    private PackExport(SoundLibrary library, PackLimits limits, ImmutableArray<Sound> sounds, ImmutableArray<Sound> leftOut)
    {
        _library = library;
        _limits = limits;
        Sounds = sounds;
        LeftOut = leftOut;
        var files = sounds.DistinctBy(sound => sound.Media!.FileName).ToList();
        TotalBytes = files.Sum(sound => sound.Media!.ByteLength);
        var duration = files.DistinctBy(sound => sound.Media!.Sha256).Sum(sound => sound.Analysis?.Duration.TotalSeconds ?? 0);
        Problem = sounds.Length > limits.MaxSounds || TotalBytes > limits.MaxTotalBytes ? PackProblem.TooLarge
            : duration > limits.MaxDuration.TotalSeconds ? PackProblem.TooLong
            : null;
    }

    /// <summary>Gets the sounds that will be in the pack.</summary>
    public ImmutableArray<Sound> Sounds { get; }

    /// <summary>Gets the sounds that cannot be in the pack, because their file is missing or cannot be played.</summary>
    public ImmutableArray<Sound> LeftOut { get; }

    /// <summary>Gets how large the sound files are, all together. The pack is a little larger.</summary>
    public long TotalBytes { get; }

    /// <summary>Gets how many sounds have a part cut off, which the pack holds all the same.</summary>
    public int TrimmedSounds => Sounds.Count(sound => sound.Trim is { } trim && (trim.Start > 0 || trim.End is not null));

    /// <summary>Gets why no pack can be made of these sounds, or <see langword="null"/>. SoundNation would refuse to import it.</summary>
    public PackProblem? Problem { get; }

    /// <summary>
    /// Looks at the sounds and their files.
    /// </summary>
    /// <param name="library">The library.</param>
    /// <param name="sounds">The sounds, in the order they get in the pack. Unknown ones are ignored.</param>
    /// <returns>What would be exported.</returns>
    public static Task<PackExport> PrepareAsync(SoundLibrary library, IReadOnlyList<SoundId> sounds) => PrepareAsync(library, sounds, PackLimits.Default);

    internal static Task<PackExport> PrepareAsync(SoundLibrary library, IReadOnlyList<SoundId> sounds, PackLimits limits)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(sounds);

        // Looking at every file can take a moment, so not on the caller's thread.
        return Task.Run(() =>
        {
            var snapshot = library.Snapshot;
            var known = sounds.Select(id => snapshot.TryGetSound(id, out var sound) ? sound : null).OfType<Sound>().ToLookup(IsUsable);
            return new PackExport(library, limits, [.. known[true]], [.. known[false]]);
        });

        // A file whose length is right counts as fine unless decoding it found something else.
        bool IsUsable(Sound sound)
        {
            var state = library.GetMediaState(sound.Id);
            state = state == MediaState.Missing ? library.CheckMedia(sound.Id) : state;
            return state == MediaState.Available && library.Media.Check(sound.Media!) == MediaState.Available;
        }
    }

    /// <summary>
    /// Writes the pack. The file appears only when it is complete, and replaces one that is there.
    /// </summary>
    /// <param name="path">The pack file.</param>
    /// <param name="about">What the user wrote about the pack.</param>
    /// <param name="progress">Told how many of the sounds are written.</param>
    /// <param name="cancellationToken">Cancels writing; nothing is left behind.</param>
    /// <exception cref="PackException">The file of a sound is damaged, or the pack would be too large.</exception>
    /// <exception cref="IOException">A file could not be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a file was denied.</exception>
    public Task WriteAsync(string path, PackInfo about, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(about);
        return Task.Run(() => WriteCoreAsync(Path.GetFullPath(path), about, progress, cancellationToken), cancellationToken);
    }

    private static Stream OpenNew(ZipArchive archive, string name, CompressionLevel compression)
    {
        // Sound files hardly get smaller. The time is the earliest a ZIP file can have, not when this was made.
        var entry = archive.CreateEntry(name, compression);
        entry.LastWriteTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return entry.Open();
    }

    private async Task WriteCoreAsync(string path, PackInfo about, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        if (Problem is { } problem || Sounds.IsEmpty)
        {
            throw new PackException(Problem ?? PackProblem.Damaged, "No pack can be made of these sounds.");
        }

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using (file.ConfigureAwait(false))
            {
                using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await WriteFilesAsync(archive, about, progress, cancellationToken).ConfigureAwait(false);
                }

                if (file.Length > _limits.MaxFileBytes)
                {
                    throw new PackException(PackProblem.TooLarge, "The pack is too large.");
                }

                // The rename must not reach the disk before the data does.
                file.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await FileRetry.RunAsync(() => File.Move(tempPath, path, overwrite: true)).ConfigureAwait(false);
        }
        finally
        {
            // Does nothing once the file has its name.
            File.Delete(tempPath);
        }
    }

    private async Task WriteFilesAsync(ZipArchive archive, PackInfo about, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var written = new HashSet<string>(StringComparer.Ordinal);
        var sounds = ImmutableArray.CreateBuilder<PackSound>(Sounds.Length);
        foreach (var sound in Sounds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (written.Add(SoundPack.MediaName(sound.Media!)))
            {
                await CopyAsync(archive, sound, cancellationToken).ConfigureAwait(false);
            }

            // A sound without its picture is still worth sharing. The app would refuse one it did not make.
            var hasImage = sound.Image is { } image
                && (written.Contains(SoundPack.ImageName(image))
                    || await TryWriteImageAsync(archive, image, written, cancellationToken).ConfigureAwait(false));
            sounds.Add(PackSound.From(sound, hasImage));
            progress?.Report(sounds.Count);
        }

        var manifest = new PackManifest
        {
            Format = PackManifest.FormatName,
            Version = PackManifest.CurrentVersion,
            Name = SoundPack.CleanText(about.Name),
            Author = SoundPack.CleanText(about.Author),
            License = SoundPack.CleanText(about.License),
            Description = SoundPack.CleanDescription(about.Description),
            Sounds = sounds.ToImmutable(),
        };
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, PackJsonContext.Strict.PackManifest);
        if (json.Length > _limits.MaxManifestBytes)
        {
            throw new PackException(PackProblem.TooLarge, "pack.json is too large.");
        }

        var target = OpenNew(archive, SoundPack.ManifestName, CompressionLevel.Optimal);
        await using (target.ConfigureAwait(false))
        {
            await target.WriteAsync(json, cancellationToken).ConfigureAwait(false);
        }
    }

    // Checked against its name, because whoever gets the pack will do so too.
    private async Task CopyAsync(ZipArchive archive, Sound sound, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var source = _library.Media.OpenRead(sound.Media!);
        await using (source.ConfigureAwait(false))
        {
            var target = OpenNew(archive, SoundPack.MediaName(sound.Media!), CompressionLevel.NoCompression);
            await using (target.ConfigureAwait(false))
            {
                var buffer = new byte[128 * 1024];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != sound.Media!.Sha256)
        {
            throw new PackException(PackProblem.UnusableSound, "The file of a sound is damaged.") { SoundName = sound.Name };
        }
    }

    private async Task<bool> TryWriteImageAsync(ZipArchive archive, SoundImage image, HashSet<string> written, CancellationToken cancellationToken)
    {
        if (await _library.Images.ReadAsync(image, cancellationToken).ConfigureAwait(false) is not { } png || !PackPicture.IsAllowed(png))
        {
            return false;
        }

        var target = OpenNew(archive, SoundPack.ImageName(image), CompressionLevel.NoCompression);
        await using (target.ConfigureAwait(false))
        {
            await target.WriteAsync(png, cancellationToken).ConfigureAwait(false);
        }

        written.Add(SoundPack.ImageName(image));
        return true;
    }
}
