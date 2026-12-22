using System.Security.Cryptography;
using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Library;

namespace SoundNation.Core.Tests.Library;

/// <summary>
/// Favorites, colours, emojis and pictures of sounds, and moving sounds on a board.
/// </summary>
public sealed class LibraryLookTests : IDisposable
{
    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly string _folder;
    private readonly string _images;

    public LibraryLookTests()
    {
        _folder = _directory.Combine("Library");
        _images = Path.Combine(_folder, "Images");
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task TheLookIsStoredInOneStepAndThereAfterReopening()
    {
        var png = Png(1);
        Sound sound;
        await using (var library = await OpenAsync())
        {
            sound = await AddAsync(library, "horn");
            var changes = 0;
            library.Changed += (_, _) => changes++;
            using var stored = await library.Images.StoreAsync(png, _cancellationToken);

            Assert.True(library.SetSoundLook(sound.Id, "red", "📣 horn", stored.Image));
            Assert.True(library.SetSoundFavorite(sound.Id, true));
            Assert.False(library.SetSoundFavorite(SoundId.New(), true));
            Assert.Equal(2, changes);
        }

        await using var reopened = await OpenAsync();
        Assert.Equal((0, 0), (reopened.OpenReport.Repairs, reopened.OpenReport.DeletedMediaFiles));
        reopened.Snapshot.TryGetSound(sound.Id, out var loaded);
        Assert.Equal((true, "red", "📣"), (loaded!.IsFavorite, loaded.Color, loaded.Emoji));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(png)) + ".png", loaded.Image!.FileName);
        Assert.Equal(png, await reopened.Images.ReadAsync(loaded.Image, _cancellationToken));

        Assert.True(reopened.SetSoundLook(sound.Id, null, " ", null));
        Assert.True(reopened.SetSoundFavorite(sound.Id, false));
        reopened.Snapshot.TryGetSound(sound.Id, out var plain);
        Assert.Equal((null, null, null, null), (plain!.IsFavorite, plain.Color, plain.Emoji, plain.Image));
    }

    [Theory]
    [InlineData("👩‍👩‍👧‍👦👍", "👩‍👩‍👧‍👦")]
    [InlineData("👍🏽", "👍🏽")]
    [InlineData("🇩🇪🇫🇷", "🇩🇪")]
    [InlineData("\u0000\n", null)]
    [InlineData("\uD83D", "\uFFFD")]
    [InlineData(null, null)]
    public void AnEmojiIsOneCharacter(string? text, string? expected) => Assert.Equal(expected, LibraryNames.ForEmoji(text));

    [Fact]
    public async Task APictureNobodyTookIsDeletedAndOneInUseIsNot()
    {
        await using var library = await OpenAsync();
        var sound = await AddAsync(library, "horn");
        var other = await AddAsync(library, "drum");

        (await library.Images.StoreAsync(Png(1), _cancellationToken)).Dispose();
        Assert.Empty(Directory.GetFiles(_images));

        SoundImage image;
        using (var stored = await library.Images.StoreAsync(Png(2), _cancellationToken))
        {
            image = stored.Image;
            library.SetSoundLook(sound.Id, null, null, image);
        }

        // Stored again and given up: the first sound still needs it. Another may simply use it too.
        (await library.Images.StoreAsync(Png(2), _cancellationToken)).Dispose();
        Assert.True(library.SetSoundLook(other.Id, null, null, image));
        Assert.Equal(image.FileName, Path.GetFileName(Assert.Single(Directory.GetFiles(_images))));
    }

    [Fact]
    public async Task OnlySmallPngPicturesOfThisLibraryAreTaken()
    {
        await using var library = await OpenAsync();
        var sound = await AddAsync(library, "horn");

        await Assert.ThrowsAsync<ArgumentException>(() => library.Images.StoreAsync([1, 2, 3], _cancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(
            () => library.Images.StoreAsync([.. PngStart, .. new byte[ImageStore.MaxBytes]], _cancellationToken));
        Assert.Throws<ArgumentException>(
            () => library.SetSoundLook(sound.Id, "red", null, new() { Sha256 = new('a', 64) }));

        library.Snapshot.TryGetSound(sound.Id, out var unchanged);
        Assert.Equal(sound, unchanged);
        Assert.Null(await library.Images.ReadAsync(new() { Sha256 = @"..\library.json" }, _cancellationToken));
        Assert.Null(await library.Images.ReadAsync(new() { Sha256 = new('a', 64) }, _cancellationToken));
    }

    [Fact]
    public async Task ADamagedPictureIsNotShownAndIsReplacedByTheSameOne()
    {
        var png = Png(1);
        await using var library = await OpenAsync();
        var sound = await AddAsync(library, "horn");
        using var stored = await library.Images.StoreAsync(png, _cancellationToken);
        library.SetSoundLook(sound.Id, null, null, stored.Image);
        await File.WriteAllBytesAsync(Path.Combine(_images, stored.Image.FileName), Png(2), _cancellationToken);

        Assert.Null(await library.Images.ReadAsync(stored.Image, _cancellationToken));
        (await library.Images.StoreAsync(png, _cancellationToken)).Dispose();
        Assert.Equal(png, await library.Images.ReadAsync(stored.Image, _cancellationToken));
    }

    [Fact]
    public async Task AnUnusedPictureIsDeletedOnlyOnceThePreviousCopyDoesNotNameIt()
    {
        Sound sound;
        await using (var library = await OpenAsync())
        {
            sound = await AddAsync(library, "horn");
            using var stored = await library.Images.StoreAsync(Png(1), _cancellationToken);
            library.SetSoundLook(sound.Id, null, null, stored.Image);
        }

        await File.WriteAllTextAsync(Path.Combine(_images, "mine.png"), "x", _cancellationToken);
        await using (var library = await OpenAsync())
        {
            library.SetSoundLook(sound.Id, null, null, null);
        }

        await using (var library = await OpenAsync())
        {
            Assert.Equal(0, library.OpenReport.DeletedMediaFiles);
            library.AddBoard("any other change");
        }

        await using var last = await OpenAsync();
        Assert.Equal(1, last.OpenReport.DeletedMediaFiles);
        Assert.Equal("mine.png", Path.GetFileName(Assert.Single(Directory.GetFiles(_images))));
    }

    [Fact]
    public async Task APictureEntryThatIsDroppedKeepsTheFileAndACopyOfTheDocument()
    {
        await using (var library = await OpenAsync())
        {
            var sound = await AddAsync(library, "horn");
            using var stored = await library.Images.StoreAsync(Png(1), _cancellationToken);
            library.SetSoundLook(sound.Id, "no such colour", null, stored.Image);
        }

        var path = Path.Combine(_folder, SoundLibrary.DocumentFileName);
        var json = await File.ReadAllTextAsync(path, _cancellationToken);
        await File.WriteAllTextAsync(path, json.Replace("\"image\": {\r\n        \"sha256\": \"", "\"image\": {\r\n        \"sha256\": \"x", StringComparison.Ordinal).Replace("\"image\": {\n        \"sha256\": \"", "\"image\": {\n        \"sha256\": \"x", StringComparison.Ordinal), _cancellationToken);
        for (var i = 0; i < 4; i++)
        {
            await using var library = await OpenAsync();
            var sound = Assert.Single(library.Snapshot.Sounds);
            Assert.Null(sound.Image);
            Assert.Equal("no such colour", sound.Color);
            Assert.Contains(SoundPalette.ColorOf(sound), SoundPalette.Names);
            Assert.Single(Directory.GetFiles(_images));
            Assert.Equal(i == 0, library.OpenReport.KeptAs is not null);
            library.AddBoard();
        }
    }

    [Fact]
    public void TheAutomaticColourStaysTheSameAndUsesTheWholePalette()
    {
        var sounds = Enumerable.Range(0, 1000).Select(_ => new Sound { Id = SoundId.New() }).ToList();

        Assert.Equal(8, SoundPalette.Names.Distinct().Count());
        Assert.All(sounds, sound => Assert.Equal(SoundPalette.ColorOf(sound), SoundPalette.ColorOf(sound with { Name = "x", Color = "none" })));
        Assert.Equal(8, sounds.Select(SoundPalette.ColorOf).Distinct().Count());
        Assert.Equal("teal", SoundPalette.ColorOf(sounds[0] with { Color = "teal" }));
    }

    [Theory]
    [InlineData(0, 2, "BACD")] // before C
    [InlineData(0, 1, "ABCD")] // it is there already
    [InlineData(0, 0, "ABCD")]
    [InlineData(3, 0, "DABC")]
    [InlineData(2, 1, "ACBD")]
    [InlineData(0, null, "BCDA")]
    [InlineData(3, null, "ABCD")]
    public async Task ASoundMovesOnItsBoard(int moved, int? before, string expected)
    {
        await using var library = await OpenAsync();
        var board = library.AddBoard();
        var sounds = new List<Sound>();
        foreach (var name in "ABCD")
        {
            var sound = await AddAsync(library, name.ToString());
            sounds.Add(sound);
            library.AddToBoard(board.Id, sound.Id);
        }

        Assert.True(library.MoveInBoard(board.Id, sounds[moved].Id, before is { } index ? sounds[index].Id : null));

        var order = library.Snapshot.Boards[0].Items.Select(item => sounds.Single(sound => sound.Id == item.Sound).Name);
        Assert.Equal(expected, string.Concat(order));
    }

    [Fact]
    public async Task MovingKeepsSoundsAddedMeanwhileAndRefusesUnknownOnes()
    {
        await using var library = await OpenAsync();
        var board = library.AddBoard();
        var a = await AddAsync(library, "a");
        var b = await AddAsync(library, "b");
        var elsewhere = await AddAsync(library, "c");
        library.SetBoardSounds(board.Id, [a.Id, b.Id]);
        var before = library.Snapshot;

        Assert.False(library.MoveInBoard(board.Id, elsewhere.Id));
        Assert.False(library.MoveInBoard(board.Id, a.Id, elsewhere.Id));
        Assert.False(library.MoveInBoard(BoardId.New(), a.Id));
        Assert.Same(before, library.Snapshot);

        await Task.WhenAll(
            Task.Run(() => Repeat(() => library.MoveInBoard(board.Id, b.Id, a.Id), () => library.MoveInBoard(board.Id, a.Id, b.Id)), _cancellationToken),
            Task.Run(() => library.AddToBoard(board.Id, elsewhere.Id), _cancellationToken));
        Assert.Equal(3, library.Snapshot.Boards[0].Items.Length);

        static void Repeat(Action first, Action second)
        {
            for (var i = 0; i < 200; i++)
            {
                first();
                second();
            }
        }
    }

    [Fact]
    public async Task ASoundCanBeTakenOffABoardAlone()
    {
        await using var library = await OpenAsync();
        var board = library.AddBoard();
        var a = await AddAsync(library, "a");
        var b = await AddAsync(library, "b");
        library.SetBoardSounds(board.Id, [a.Id, b.Id]);

        Assert.True(library.RemoveFromBoard(board.Id, a.Id));

        Assert.Equal([b.Id], library.Snapshot.Boards[0].Items.Select(item => item.Sound));
        Assert.True(library.Snapshot.TryGetSound(a.Id, out _));
        var before = library.Snapshot;
        Assert.True(library.RemoveFromBoard(board.Id, a.Id));
        Assert.False(library.RemoveFromBoard(BoardId.New(), b.Id));
        Assert.Same(before, library.Snapshot);
    }

    private static byte[] Png(byte seed) => [.. PngStart, seed];

    private Task<SoundLibrary> OpenAsync() =>
        SoundLibrary.OpenAsync(_folder, new FakeTimeProvider(), cancellationToken: _cancellationToken);

    private async Task<Sound> AddAsync(SoundLibrary library, string content)
    {
        var path = _directory.Combine(content + ".mp3");
        await File.WriteAllTextAsync(path, content, _cancellationToken);
        using var stored = await library.Media.StoreAsync(path, _cancellationToken);
        return library.AddSound(stored);
    }
}
