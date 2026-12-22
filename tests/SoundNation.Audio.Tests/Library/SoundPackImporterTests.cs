using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SoundNation.Audio.Import;
using SoundNation.Audio.Library;
using SoundNation.Core.Packs;

namespace SoundNation.Audio.Tests.Library;

/// <summary>
/// Packs with the cache's decoder. What is refused and undone is in the tests of <see cref="PackImport"/>.
/// </summary>
public sealed class SoundPackImporterTests : LibraryTestBase
{
    [Fact]
    public async Task SoundsAreDecodedOneAfterTheOtherAndTheirSamplesLetGo()
    {
        using var pack = await PackAsync("first 1000", "second 2000", "first 1000");
        Decoder.Hold("second");

        var importing = new SoundPackImporter(Library, Cache).ImportAsync(pack, NoPicture, cancellationToken: Cancellation);
        await Decoder.WaitForStartsAsync(2);

        Assert.Equal(0, Cache.GetStatistics().LoadedSounds);
        Assert.Empty(Library.Snapshot.Sounds);
        Decoder.Release("second");
        var board = await importing;

        Assert.Equal(1, Decoder.MostAtOnce);
        Assert.Equal(3, board.Items.Length);
        Assert.Equal([1000, 2000, 1000], Library.Snapshot.Sounds.Select(sound => sound.Analysis!.FrameCount));

        // Now they are the user's sounds, and loaded like any other.
        Assert.True(await EndsAsync(() => Cache.GetStatistics().LoadedSounds == 2));
    }

    [Fact]
    public async Task ASoundTheLibraryHasKeepsItsSamples()
    {
        var horn = await AddAsync("horn", analysis: ControlledDecoder.Analysis(1000));
        await Cache.LoadNowAsync(horn.Id, Cancellation);
        using var pack = await PackAsync("horn 1000");

        await new SoundPackImporter(Library, Cache).ImportAsync(pack, NoPicture, cancellationToken: Cancellation);

        Assert.True(Cache.TryGet(horn.Id, out _));
        Assert.Equal(2, Library.Snapshot.Sounds.Length);
        Assert.Equal(1000, Library.Snapshot.Sounds[1].Analysis!.FrameCount);
    }

    [Theory]
    [InlineData(SoundDecodeFailure.Damaged)]
    [InlineData(SoundDecodeFailure.TooLong)]
    [InlineData(SoundDecodeFailure.UnsupportedFormat)]
    public async Task ASoundThatCannotBeDecodedRefusesThePackAndIsNamed(SoundDecodeFailure failure)
    {
        using var pack = await PackAsync("first 1000", "second 2000");
        Decoder.Failures["second"] = failure;

        var exception = await Assert.ThrowsAsync<PackException>(
            () => new SoundPackImporter(Library, Cache).ImportAsync(pack, NoPicture, cancellationToken: Cancellation));

        Assert.Equal((PackProblem.UnusableSound, "Sound 1", "Failure of second."), (exception.Problem, exception.SoundName, exception.Reason));
        Assert.Empty(Library.Snapshot.Sounds);
        Assert.Empty(Directory.GetFiles(MediaFolder));
        Assert.Equal(0, Cache.GetStatistics().LoadedSounds);
    }

    [Fact]
    public async Task CancellingStopsTheDecoderAndLeavesNothing()
    {
        using var pack = await PackAsync("first 1000", "second 2000");
        Decoder.Hold("second");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var importing = new SoundPackImporter(Library, Cache).ImportAsync(pack, NoPicture, cancellationToken: cancellation.Token);
        await Decoder.WaitForStartsAsync(2);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importing);

        Assert.Empty(Library.Snapshot.Sounds);

        // The decoder may hold the file open a moment longer; Windows deletes it when it lets go.
        Assert.True(await EndsAsync(() => Directory.GetFiles(MediaFolder).Length == 0));
    }

    private static Task<byte[]> NoPicture(byte[] png, CancellationToken cancellationToken) => throw new InvalidOperationException();

    // The texts are files the controlled decoder understands.
    private async Task<SoundPack> PackAsync(params string[] contents)
    {
        var path = Source("pack", content: "", extension: ".snpack");
        await using (var archive = await ZipFile.OpenAsync(path, ZipArchiveMode.Update, Cancellation))
        {
            var sounds = contents.Select((content, index) =>
                $$"""{ "name": "Sound {{index}}", "media": { "sha256": "{{Hash(content)}}", "extension": ".mp3", "byteLength": {{content.Length}} } }""");
            var json = $$"""{ "format": "soundnation-pack", "version": 1, "name": "Pack", "sounds": [ {{string.Join(", ", sounds)}} ] }""";
            await WriteAsync(archive, "pack.json", json);
            foreach (var content in contents.Distinct())
            {
                await WriteAsync(archive, $"Media/{Hash(content)}.mp3", content);
            }
        }

        return await SoundPack.OpenAsync(path, Cancellation);

        static async Task WriteAsync(ZipArchive archive, string name, string content)
        {
            await using var entry = await archive.CreateEntry(name).OpenAsync(Cancellation);
            await entry.WriteAsync(Encoding.UTF8.GetBytes(content), Cancellation);
        }

        static string Hash(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }
}
