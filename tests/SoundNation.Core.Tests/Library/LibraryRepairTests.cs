using SoundNation.Core.Library;

namespace SoundNation.Core.Tests.Library;

public class LibraryRepairTests
{
    private static readonly string Hash = new('a', 64);

    [Fact]
    public void AValidDocumentIsNotChanged()
    {
        var sound = Valid();
        var document = new LibraryDocument
        {
            Sounds = [sound],
            Boards = [new() { Id = BoardId.New(), Name = "Main", Items = [new() { Sound = sound.Id }] }],
        };

        var (repaired, repairs) = LibraryRepair.Apply(document);

        Assert.Equal(0, repairs);
        Assert.Equal(document.Sounds, repaired.Sounds);
        Assert.Equal(document.Boards, repaired.Boards);
    }

    [Fact]
    public void MissingListsBecomeEmptyAndCountAsRepairs()
    {
        var (document, repairs) = LibraryRepair.Apply(new() { Sounds = default, Boards = default });

        Assert.Equal(2, repairs);
        Assert.Empty(document.Sounds);
        Assert.Empty(document.Boards);
    }

    [Fact]
    public void EmptyAndRepeatedIdsAreReplaced()
    {
        var first = Valid();
        var board = new Board { Id = BoardId.New(), Name = "A", Items = [new() { Sound = first.Id }] };

        var (document, repairs) = LibraryRepair.Apply(new()
        {
            Sounds = [first, first with { Name = "Copy" }, first with { Id = default }],
            Boards = [board, board, board with { Id = default }],
        });

        Assert.Equal(4, repairs);
        Assert.Equal(first.Id, document.Sounds[0].Id);
        Assert.Equal(3, document.Sounds.Select(sound => sound.Id).Distinct().Count());
        Assert.DoesNotContain(document.Sounds, sound => sound.Id.IsEmpty);
        Assert.Equal(3, document.Boards.Select(item => item.Id).Distinct().Count());
        Assert.DoesNotContain(document.Boards, item => item.Id.IsEmpty);
    }

    [Fact]
    public void BoardsLoseUnknownSoundsRepeatsAndNulls()
    {
        var sound = Valid();
        var (document, repairs) = LibraryRepair.Apply(new()
        {
            Sounds = [sound, null!],
            Boards = [new() { Id = BoardId.New(), Name = "", Items = [new() { Sound = sound.Id }, null!, new() { Sound = SoundId.New() }, new() { Sound = sound.Id }] }, null!],
        });

        Assert.Equal(3, repairs);
        var board = Assert.Single(document.Boards);
        Assert.Equal("Board 1", board.Name);
        Assert.Equal(sound.Id, Assert.Single(board.Items).Sound);
    }

    [Theory]
    [InlineData("  Air horn \n", "Air horn")]
    [InlineData("a\u202Eb\u2066c\u0000d", "abcd")]
    [InlineData("\uD83D\uDC68\u200D\uD83D\uDC69", "\uD83D\uDC68\u200D\uD83D\uDC69")]
    [InlineData("", "horn")]
    [InlineData(null, "horn")]
    public void NamesAreCleaned(string? name, string expected)
    {
        var media = Valid().Media! with { OriginalFileName = "horn.mp3" };

        var (document, _) = LibraryRepair.Apply(new() { Sounds = [Valid() with { Name = name!, Media = media }] });

        Assert.Equal(expected, document.Sounds[0].Name);
    }

    [Fact]
    public void ALongNameIsNotCutInsideACharacter()
    {
        const string Family = "\uD83D\uDC68\u200D\uD83D\uDC69";

        var name = LibraryNames.Clean(new string('x', LibraryNames.MaxLength - 2) + Family);

        Assert.Equal(new string('x', LibraryNames.MaxLength - 2), name);
    }

    [Theory]
    [InlineData(@"C:\Users\someone\horn.mp3", "horn.mp3")]
    [InlineData("/home/someone/horn.mp3", "horn.mp3")]
    [InlineData(@"folder\", null)]
    public void AnOriginalFileNameLosesItsFolder(string name, string? expected) => Assert.Equal(expected, LibraryNames.ForFile(name));

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 12)]
    [InlineData(-300, -60)]
    [InlineData(0, 0)]
    public void VolumesAreBroughtIntoRange(double volume, double expected)
    {
        var (document, _) = LibraryRepair.Apply(new() { Sounds = [Valid() with { VolumeDb = volume }] });

        Assert.Equal(expected, document.Sounds[0].VolumeDb);
    }

    [Theory]
    [InlineData(0, 0, 0, -10.0)]
    [InlineData(100, -1, 50, -10.0)]
    [InlineData(100, 60, 50, -10.0)]
    [InlineData(100, 0, 101, -10.0)]
    [InlineData(100, 0, 100, double.NegativeInfinity)]
    public void MeasurementsThatCannotBeRightAreDropped(long frames, long start, long end, double lufs)
    {
        var analysis = new SoundAnalysis { FrameCount = frames, AudibleStartFrame = start, AudibleEndFrame = end, IntegratedLufs = lufs };

        Assert.Null(LibraryRepair.Repair(analysis));
    }

    [Theory]
    [InlineData(@"..\..\x", ".mp3")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", ".mp3")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", ".mp3")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", ".exe")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", @".mp3\..\x")]
    [InlineData(null, null)]
    public void MediaThatNamesNoLibraryFileIsDropped(string? hash, string? extension)
    {
        var (document, repairs) = LibraryRepair.Apply(new()
        {
            Sounds = [Valid() with { Media = new() { Sha256 = hash!, Extension = extension!, ByteLength = 1 } }],
        });

        Assert.Equal(1, repairs);
        Assert.Null(document.Sounds[0].Media);
    }

    [Fact]
    public void TheCaseOfAMediaFilesNameIsCorrected()
    {
        var sound = Valid();

        var (document, repairs) = LibraryRepair.Apply(new()
        {
            Sounds = [sound with { Media = sound.Media! with { Sha256 = Hash.ToUpperInvariant(), Extension = ".Mp3" } }],
        });

        Assert.Equal(1, repairs);
        Assert.Equal(sound, document.Sounds[0]);
    }

    private static Sound Valid() => new()
    {
        Id = SoundId.New(),
        Name = "Horn",
        Media = new() { Sha256 = Hash, Extension = ".mp3", ByteLength = 5, OriginalFileName = "horn.mp3" },
        Analysis = new() { FrameCount = 100, AudibleEndFrame = 100, IntegratedLufs = -10 },
    };
}
