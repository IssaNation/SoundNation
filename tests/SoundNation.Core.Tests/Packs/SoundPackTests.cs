using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SoundNation.Core.Library;
using SoundNation.Core.Packs;

namespace SoundNation.Core.Tests.Packs;

/// <summary>
/// What is read from a pack, and above all what is refused. The files are made by hand.
/// </summary>
public sealed class SoundPackTests : IDisposable
{
    private const string Manifest = """{ "format": "soundnation-pack", "version": 1, "name": "Horns", "sounds": [ $sounds ] }""";

    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    // ---- What a pack says ----

    [Fact]
    public async Task APackIsReadAsItWasWritten()
    {
        var png = Png(256, 1);
        using var pack = await OpenAsync(new HandMadeZip()
            .Add("pack.json", $$"""
                {
                  "format": "soundnation-pack", "version": 1,
                  "name": "Horns", "author": "Someone", "license": "CC0", "description": "Loud\r\nones",
                  "sounds": [
                    {
                      "name": "Airhorn", "media": {{Media("horn")}}, "volumeDb": -6.5, "normalize": false,
                      "color": "red", "emoji": "🎺", "image": { "sha256": "{{Hash(png)}}" },
                      "play": { "mode": "Overlap", "loop": true, "audience": "Others", "stopOthers": true, "muteMicrophone": true },
                      "trim": { "start": 1, "end": 2.5, "fadeIn": 0.1, "fadeOut": 0.2 }
                    },
                    { "name": "Quack", "media": {{Media("quack")}} }
                  ]
                }
                """)
            .Add(MediaName("horn"), "horn")
            .Add(MediaName("quack"), Encoding.UTF8.GetBytes("quack"), deflate: true)
            .Add($"Images/{Hash(png)}.png", png));

        Assert.Equal(("Horns", "Someone", "CC0", "Loud ones"), (pack.Name, pack.Author, pack.License, pack.Description));
        Assert.Equal(
            new Sound
            {
                Name = "Airhorn",
                Media = new() { Sha256 = Hash("horn"), Extension = ".mp3", ByteLength = 4 },
                VolumeDb = -6.5,
                Normalize = false,
                Color = "red",
                Emoji = "🎺",
                Image = new() { Sha256 = Hash(png) },
                Play = new() { Mode = PlayMode.Overlap, Loop = true, Audience = SoundAudience.Others, StopOthers = true, MuteMicrophone = true },
                Trim = new() { Start = 1, End = 2.5, FadeIn = 0.1, FadeOut = 0.2 },
            },
            pack.Sounds[0]);
        Assert.Equal(new Sound { Name = "Quack", Media = new() { Sha256 = Hash("quack"), Extension = ".mp3", ByteLength = 5 } }, pack.Sounds[1]);
        Assert.Equal("quack", await ReadAsync(pack, 1));
        Assert.Equal(png, await pack.ReadImageAsync(pack.Sounds[0].Image!, _cancellationToken));
    }

    [Fact]
    public async Task ValuesFromAPackAreCleanedLikeTheLibrarysOwn()
    {
        var zip = new HandMadeZip()
            .Add("pack.json", $$"""
                {
                  "format": "soundnation-pack", "version": 1, "name": " \u202Eevil\u0000 ", "author": " ", "description": "{{new string('d', 5000)}}",
                  "sounds": [
                    {
                      "name": "\u202E\u0007", "media": {{Media("horn")}}, "volumeDb": 1e999, "color": "ultraviolet", "emoji": "abc",
                      "play": { "mode": "Explode", "audience": "Martians" }, "trim": { "start": -5, "end": -1, "fadeIn": 1e999 },
                      "id": "11111111-1111-1111-1111-111111111111", "isFavorite": true, "hotkey": { "key": 5 }, "addedUtc": "2020-01-01T00:00:00Z",
                      "future": { "a": [ 1 ] }
                    }
                  ],
                  "settings": { "lowImpactMode": true }
                }
                """)
            .Add(MediaName("horn"), "horn");
        using var pack = await OpenAsync(zip);

        Assert.Equal(("evil", null), (pack.Name, pack.Author));
        Assert.Equal(1000, pack.Description!.Length);

        // Compared as a whole: nothing of the ID, the hotkey, the favorite, the date or the unknown keys is in it.
        Assert.Equal(
            new Sound
            {
                Name = "Sound",
                Media = new() { Sha256 = Hash("horn"), Extension = ".mp3", ByteLength = 4 },
                VolumeDb = PlaybackGain.MaxVolumeDb,
                Emoji = "a",
                Play = new() { Audience = SoundAudience.Me },
            },
            Assert.Single(pack.Sounds));
    }

    [Fact]
    public async Task FilesThePackDoesNotNameAreNeverRead()
    {
        // Among them names that would lead out of a folder.
        using var pack = await OpenAsync(OneSound()
            .Add("../../evil.exe", "evil")
            .Add(@"..\..\evil.dll", "evil")
            .Add("C:/Windows/evil.dll", "evil")
            .Add("Media/", "")
            .Add("settings.json", "{}")
            .Add("bomb", new byte[1_000_000], deflate: true, claimedLength: 5));

        Assert.Equal("horn", await ReadAsync(pack));
        Assert.Equal(["pack.snpack"], Directory.GetFileSystemEntries(_directory.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task NobodyCanChangeAPackWhileItIsOpen()
    {
        using var pack = await OpenAsync(OneSound());

        Assert.Throws<IOException>(() => File.WriteAllText(_directory.Combine("pack.snpack"), "other"));
        Assert.Equal("horn", await ReadAsync(pack));
    }

    [Fact]
    public async Task ARefusedPackIsNotKeptOpen()
    {
        await RefusedAsync(PackProblem.NotAPack, new HandMadeZip().Add("readme.txt", "hello"));

        File.Delete(_directory.Combine("pack.snpack"));
    }

    // ---- The outline of the ZIP file ----

    [Theory]
    [InlineData("")]
    [InlineData("PK")]
    [InlineData("This is a text file and nothing else, long enough to hold an end record.")]
    public async Task AFileThatIsNoZipIsNoPack(string content)
    {
        await RefusedAsync(PackProblem.NotAPack, Encoding.ASCII.GetBytes(content));
    }

    [Fact]
    public async Task AZipFileWithoutAManifestIsNoPack()
    {
        await RefusedAsync(PackProblem.NotAPack, new HandMadeZip().Add("Pack.json", Manifest));
        await RefusedAsync(PackProblem.NotAPack, new HandMadeZip().Add("folder/pack.json", Manifest));
        await RefusedAsync(PackProblem.NotAPack, new HandMadeZip());
    }

    [Fact]
    public async Task AFileOverTheLimitIsRefusedBeforeAnythingIsRead()
    {
        var file = OneSound().ToArray();

        using (await OpenAsync(file, new() { MaxFileBytes = file.Length }))
        {
        }

        await RefusedAsync(PackProblem.TooLarge, file, new() { MaxFileBytes = file.Length - 1 });
    }

    [Fact]
    public async Task TooManyFilesAreRefusedWhateverTheEndRecordSays()
    {
        var zip = OneSound();
        for (var i = zip.Entries; i < 2500; i++)
        {
            zip.Add(i.ToString(CultureInfo.InvariantCulture), "");
        }

        using (await OpenAsync(zip))
        {
        }

        zip.Add("one more", "");
        await RefusedAsync(PackProblem.TooLarge, zip);
        zip.ClaimedEntries = 2;
        await RefusedAsync(PackProblem.Damaged, zip);
    }

    [Fact]
    public async Task AListOfFilesOverTheLimitIsRefusedWhateverTheEndRecordSays()
    {
        var zip = OneSound();
        for (var i = 0; i < 20; i++)
        {
            zip.Add(new string((char)('a' + i), 60_000), "");
        }

        await RefusedAsync(PackProblem.TooLarge, zip);
        zip.ClaimedDirectoryBytes = 1000;
        await RefusedAsync(PackProblem.Damaged, zip);
    }

    [Fact]
    public async Task Zip64IsRefused()
    {
        var locator = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064b50);
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.BeforeEndRecord = locator));

        // Hidden in the list of files.
        var length = OneSound().ToArray().Length - 22 - DirectoryStart(OneSound());
        await RefusedAsync(PackProblem.Damaged, OneSound(zip =>
        {
            zip.BeforeEndRecord = locator;
            zip.ClaimedDirectoryBytes = length + locator.Length;
        }));

        // The values that send a reader to the ZIP64 record.
        await RefusedAsync(PackProblem.TooLarge, OneSound(zip => zip.ClaimedEntries = 0xFFFF));
        await RefusedAsync(PackProblem.TooLarge, OneSound(zip => zip.ClaimedDirectoryBytes = -1));
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.ClaimedDirectoryStart = -1));
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.Disk = 0xFFFF));
    }

    [Fact]
    public async Task AnEndRecordThatLiesIsRefused()
    {
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.ClaimedEntries = 1));
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.ClaimedEntries = 3));
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.ClaimedDirectoryStart = 0));
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.BeforeEndRecord = [1]));
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.Disk = 1));

        // With a comment there could be two end records.
        await RefusedAsync(PackProblem.NotAPack, OneSound(zip => zip.Comment = "hello"));
        await RefusedAsync(PackProblem.NotAPack, [.. OneSound().ToArray(), 0]);
    }

    [Theory]
    [InlineData("pack.json", "pack.json")]
    [InlineData("a.txt", "A.TXT")]
    [InlineData("Media/x", @"media\X")]
    public async Task TwoFilesWithOneNameAreRefused(string first, string second)
    {
        await RefusedAsync(PackProblem.Damaged, OneSound(zip => zip.Add(first, "1").Add(second, "2")));
    }

    [Fact]
    public async Task ACutOrChangedFileNeverDoesMoreThanGetRefused()
    {
        var file = OneSound().ToArray();
        for (var length = 0; length < file.Length; length += 7)
        {
            await RefusedAsync(null, file[..length]);
        }

        for (var i = 0; i < file.Length; i++)
        {
            var changed = file.ToArray();
            changed[i] ^= (byte)(i % 2 == 0 ? 0xFF : 1);
            try
            {
                // Some changes do not matter here, such as one of a date. Wrong content is noticed when it is stored.
                using var pack = await OpenAsync(changed);
                await ReadAsync(pack);
            }
            catch (PackException)
            {
            }
        }
    }

    // ---- pack.json ----

    [Theory]
    [InlineData("not json", PackProblem.Damaged)]
    [InlineData("null", PackProblem.NotAPack)]
    [InlineData("{}", PackProblem.NotAPack)]
    [InlineData("""{ "format": "other", "version": 1, "sounds": [ $sound ] }""", PackProblem.NotAPack)]
    [InlineData("""{ "format": "soundnation-pack", "sounds": [ $sound ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 0, "sounds": [ $sound ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 2, "sounds": "somewhere else" }""", PackProblem.NewerVersion)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1 }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "sounds": null }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "sounds": [] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "sounds": [ $sound, null ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "sounds": [ { "name": "A" } ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "sounds": [ $sound ], "sounds": [ $sound ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "name": "A", "name": "B", "sounds": [ $sound ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "other": 1, "other": 2, "sounds": [ $sound ] }""", PackProblem.Damaged)]
    [InlineData("""{ "format": "soundnation-pack", "version": 1, "sounds": [ $sound ], } // comment""", PackProblem.Damaged)]
    public async Task AManifestThatIsWrongIsRefused(string json, PackProblem problem)
    {
        await RefusedAsync(problem, new HandMadeZip()
            .Add("pack.json", json.Replace("$sound", $$"""{ "media": {{Media("horn")}} }""", StringComparison.Ordinal))
            .Add(MediaName("horn"), "horn"));
    }

    [Fact]
    public async Task AManifestOverTheLimitIsRefusedWhateverItsHeaderSays()
    {
        var json = Encoding.UTF8.GetBytes(Sounds(Media("horn")) + new string(' ', 4 << 20));

        await RefusedAsync(PackProblem.TooLarge, new HandMadeZip()
            .Add("pack.json", json, deflate: true)
            .Add(MediaName("horn"), "horn"));
        await RefusedAsync(null, new HandMadeZip()
            .Add("pack.json", json, deflate: true, claimedLength: 100)
            .Add(MediaName("horn"), "horn"));
    }

    [Fact]
    public async Task MoreThanAThousandSoundsAreRefused()
    {
        using (var pack = await OpenAsync(Make(1000)))
        {
            Assert.Equal(1000, pack.Sounds.Length);
        }

        await RefusedAsync(PackProblem.TooLarge, Make(1001));

        // Refused by their number, before one of them is looked at.
        await RefusedAsync(PackProblem.TooLarge, new HandMadeZip()
            .Add("pack.json", Sounds([.. Enumerable.Repeat("null", 1001)]))
            .Add(MediaName("horn"), "horn"));

        static HandMadeZip Make(int count) => new HandMadeZip()
            .Add("pack.json", Sounds([.. Enumerable.Repeat(Media("horn"), count)]))
            .Add(MediaName("horn"), "horn");
    }

    [Theory]
    [InlineData("""{ "sha256": "../../evil", "extension": ".mp3", "byteLength": 4 }""")]
    [InlineData("""{ "sha256": "$hash", "extension": ".exe", "byteLength": 4 }""")]
    [InlineData("""{ "sha256": "$hash", "extension": "/../../x.mp3", "byteLength": 4 }""")]
    [InlineData("""{ "sha256": "$hash", "extension": ".MP3", "byteLength": 4 }""")]
    [InlineData("""{ "sha256": "$HASH", "extension": ".mp3", "byteLength": 4 }""")]
    [InlineData("""{ "sha256": "$hash", "extension": ".mp3", "byteLength": -1 }""")]
    [InlineData("""{ "sha256": "$hash", "extension": ".wav", "byteLength": 4 }""")] // not in the ZIP file
    [InlineData("""{ "sha256": null, "extension": null, "byteLength": 4 }""")]
    [InlineData("""{ }""")]
    public async Task ASoundWhoseFileCannotBeInAPackIsRefused(string media)
    {
        var hash = Hash("horn");
        media = media.Replace("$hash", hash, StringComparison.Ordinal).Replace("$HASH", hash.ToUpperInvariant(), StringComparison.Ordinal);

        await RefusedAsync(PackProblem.Damaged, new HandMadeZip().Add("pack.json", Sounds(media)).Add(MediaName("horn"), "horn").Add("../../evil.mp3", "evil"));
    }

    [Theory]
    [InlineData("../../evil")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")] // not in the ZIP file
    [InlineData("")]
    public async Task ASoundWhosePictureCannotBeInAPackIsRefused(string hash)
    {
        await RefusedAsync(PackProblem.Damaged, new HandMadeZip()
            .Add("pack.json", Manifest.Replace("$sounds", $$"""{ "media": {{Media("horn")}}, "image": { "sha256": "{{hash}}" } }""", StringComparison.Ordinal))
            .Add(MediaName("horn"), "horn"));
    }

    [Fact]
    public async Task SoundsOverTheLimitAreRefusedBeforeTheyAreUnpacked()
    {
        var limits = new PackLimits { MaxTotalBytes = 2000 };
        await RefusedAsync(PackProblem.TooLarge, OneSound(length: 2001), limits);

        // Two lengths whose sum is negative.
        await RefusedAsync(PackProblem.TooLarge, new HandMadeZip()
            .Add("pack.json", Sounds(Media("a", 1500), Media("b", long.MaxValue)))
            .Add(MediaName("a"), "a")
            .Add(MediaName("b"), "b"), limits);

        // The same file twice counts once, but only if both say the same about it.
        using (await OpenAsync(new HandMadeZip().Add("pack.json", Sounds(Media("a", 1500), Media("a", 1500))).Add(MediaName("a"), "a"), limits))
        {
        }

        await RefusedAsync(PackProblem.Damaged, new HandMadeZip()
            .Add("pack.json", Sounds(Media("a", 1), Media("a", 2)))
            .Add(MediaName("a"), "a"));
    }

    // ---- Unpacking ----

    [Theory]
    [InlineData(10_000_000u)]
    [InlineData(4u)]
    [InlineData(0u)]
    public async Task ABombStopsAtThePromisedLength(uint claimedLength)
    {
        // 10 MB of zeros take 10 KB in the ZIP file.
        using var pack = await OpenAsync(new HandMadeZip()
            .Add("pack.json", Sounds(Media("horn")))
            .Add(MediaName("horn"), new byte[10_000_000], deflate: true, claimedLength));
        await using var stream = pack.OpenMedia(pack.Sounds[0].Media!);

        var read = 0L;
        var buffer = new byte[1000];
        try
        {
            int count;
            while ((count = await stream.ReadAsync(buffer, _cancellationToken)) > 0)
            {
                read += count;
            }
        }
        catch (PackException exception)
        {
            Assert.Equal(PackProblem.Damaged, exception.Problem);
        }

        Assert.InRange(read, 0, 4);
    }

    [Fact]
    public async Task WhatComesOutOfAPackIsCountedOverAllFiles()
    {
        // Pictures say nothing about their length in pack.json.
        var png = Png(1, 1, bytes: 1500);
        using var pack = await OpenAsync(
            new HandMadeZip()
                .Add("pack.json", Manifest.Replace("$sounds", $$"""{ "media": {{Media("horn")}}, "image": { "sha256": "{{Hash(png)}}" } }""", StringComparison.Ordinal))
                .Add(MediaName("horn"), "horn")
                .Add($"Images/{Hash(png)}.png", png),
            new() { MaxTotalBytes = 1000 });

        var exception = await Assert.ThrowsAsync<PackException>(() => pack.ReadImageAsync(pack.Sounds[0].Image!, _cancellationToken));

        Assert.Equal(PackProblem.TooLarge, exception.Problem);
    }

    [Fact]
    public async Task OnlySmallPngPicturesWithTheRightContentAreTaken()
    {
        await TakesAsync(true, Png(256, 256));
        await TakesAsync(false, Png(257, 1));
        await TakesAsync(false, Png(1, 257));
        await TakesAsync(false, Png(0, 1));
        await TakesAsync(false, Png(100_000, 100_000));
        await TakesAsync(false, Png(1, 1, bytes: ImageStore.MaxBytes + 1));
        await TakesAsync(false, Encoding.ASCII.GetBytes("GIF89a, not a PNG file, but long enough to be one"));
        await TakesAsync(false, Png(1, 1)[..20]);
        await TakesAsync(false, Png(1, 1), hash: Hash("other"));

        async Task TakesAsync(bool isTaken, byte[] picture, string? hash = null)
        {
            hash ??= Hash(picture);
            using var pack = await OpenAsync(new HandMadeZip()
                .Add("pack.json", Manifest.Replace("$sounds", $$"""{ "media": {{Media("horn")}}, "image": { "sha256": "{{hash}}" } }""", StringComparison.Ordinal))
                .Add(MediaName("horn"), "horn")
                .Add($"Images/{hash}.png", picture, deflate: true));
            var reading = pack.ReadImageAsync(pack.Sounds[0].Image!, _cancellationToken);
            if (isTaken)
            {
                Assert.Equal(picture, await reading);
            }
            else
            {
                Assert.Equal(PackProblem.Damaged, (await Assert.ThrowsAsync<PackException>(() => reading)).Problem);
            }
        }
    }

    [Fact]
    public async Task AFilePackedInAnUnknownWayIsRefused()
    {
        using var pack = await OpenAsync(new HandMadeZip()
            .Add("pack.json", Sounds(Media("horn")))
            .Add(MediaName("horn"), Encoding.UTF8.GetBytes("horn"), method: 99));

        Assert.Equal(PackProblem.Damaged, (await Assert.ThrowsAsync<PackException>(() => ReadAsync(pack))).Problem);
    }

    internal static byte[] Png(uint width, uint height, int bytes = 64)
    {
        var png = new byte[bytes];
        ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R']).CopyTo(png);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), width);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20), height);
        return png;
    }

    internal static string Hash(string content) => Hash(Encoding.UTF8.GetBytes(content));

    internal static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    internal static string MediaName(string content) => $"Media/{Hash(content)}.mp3";

    [SuppressMessage("Globalization", "CA1308", Justification = "Hashes are lower case.")]
    internal static string Media(string content, long? length = null) => string.Create(
        CultureInfo.InvariantCulture,
        $$"""{ "sha256": "{{Hash(content)}}", "extension": ".mp3", "byteLength": {{length ?? content.Length}} }""");

    internal static string Sounds(params string[] media) =>
        Manifest.Replace("$sounds", string.Join(",\n", media.Select(file => $$"""{ "name": "Horn", "media": {{file}} }""")), StringComparison.Ordinal);

    private static HandMadeZip OneSound(Action<HandMadeZip>? change = null, long? length = null)
    {
        var zip = new HandMadeZip().Add("pack.json", Sounds(Media("horn", length))).Add(MediaName("horn"), "horn");
        change?.Invoke(zip);
        return zip;
    }

    private static int DirectoryStart(HandMadeZip zip)
    {
        var file = zip.ToArray();
        return BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(file.Length - 6));
    }

    private Task<SoundPack> OpenAsync(HandMadeZip zip, PackLimits? limits = null) => OpenAsync(zip.ToArray(), limits);

    private async Task<SoundPack> OpenAsync(byte[] file, PackLimits? limits = null)
    {
        var path = _directory.Combine("pack.snpack");
        await File.WriteAllBytesAsync(path, file, _cancellationToken);
        return await SoundPack.OpenAsync(path, limits ?? PackLimits.Default, _cancellationToken);
    }

    private Task RefusedAsync(PackProblem? problem, HandMadeZip zip, PackLimits? limits = null) => RefusedAsync(problem, zip.ToArray(), limits);

    private async Task RefusedAsync(PackProblem? problem, byte[] file, PackLimits? limits = null)
    {
        var exception = await Assert.ThrowsAsync<PackException>(() => OpenAsync(file, limits));
        Assert.Equal(problem ?? exception.Problem, exception.Problem);
    }

    private async Task<string> ReadAsync(SoundPack pack, int sound = 0)
    {
        await using var stream = pack.OpenMedia(pack.Sounds[sound].Media!);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(_cancellationToken);
    }
}
