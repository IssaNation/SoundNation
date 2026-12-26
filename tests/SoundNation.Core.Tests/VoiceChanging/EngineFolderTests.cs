using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging;

public sealed class EngineFolderTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("")]
    [InlineData("engine")]
    [InlineData(@"tools\engine")]
    public void AnEngineIsFoundUpToTwoFoldersDeeper(string place)
    {
        var engine = MakeEngine(place);
        Assert.True(EngineFolder.IsEngine(engine));
        Assert.Equal(engine, EngineFolder.Find(_directory.Path));
        Assert.Equal(engine, EngineFolder.Find(_directory.Path + @"\"));
    }

    [Fact]
    public void AnEngineThatIsTooDeepOrHiddenIsNotFound()
    {
        MakeEngine(@"a\b\engine");
        var hidden = MakeEngine("hidden");
        File.SetAttributes(hidden, FileAttributes.Directory | FileAttributes.Hidden);
        Assert.Null(EngineFolder.Find(_directory.Path));

        // It is one all the same, for somebody who chooses it.
        Assert.Equal(hidden, EngineFolder.Find(hidden));
    }

    // All of its files can be there before it is finished.
    [Fact]
    public void AnEngineThatIsStillBeingFetchedIsNotFound()
    {
        var unfinished = MakeEngine("engine.new");
        Assert.Equal(unfinished, EngineFolder.Find(_directory.Path));

        File.WriteAllText(_directory.Combine(EngineInstaller.MarkerFileName), "{}");
        Assert.Null(EngineFolder.Find(_directory.Path));
        Assert.Null(EngineFolder.Find(unfinished));

        var finished = MakeEngine("engine");
        Assert.Equal(finished, EngineFolder.Find(_directory.Path));
    }

    [Fact]
    public void TheNearestOneCounts()
    {
        MakeEngine(@"a\engine");
        var near = MakeEngine("z");
        Assert.Equal(near, EngineFolder.Find(_directory.Path));
    }

    [Fact]
    public void WithoutAnyOneOfItsFilesItIsNoEngine()
    {
        var engine = MakeEngine("engine");
        foreach (var file in EngineFolder.RequiredFiles.Append(@"assets\hubert_base\pytorch_model.bin"))
        {
            var path = Path.Combine(engine, file);
            File.Move(path, path + ".away");
            Assert.False(EngineFolder.IsEngine(engine), file);
            File.Move(path + ".away", path);
        }

        Assert.True(EngineFolder.IsEngine(engine));
        File.Move(Path.Combine(engine, @"assets\hubert_base\pytorch_model.bin"), Path.Combine(engine, @"assets\hubert_base\model.safetensors"));
        Assert.True(EngineFolder.IsEngine(engine));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("engine")]
    [InlineData(@"\engine")]
    [InlineData("C:")]
    [InlineData("C:\\a\0b")]
    [InlineData(@"C:\<>|?*")]
    [InlineData(@"Q:\no\such\folder")]
    [InlineData(@"\\localhost\share\engine")]
    [InlineData("//localhost/share/engine")]
    [InlineData(@"\\?\UNC\localhost\share\engine")]
    public void OddInputIsNoEngine(string? folder)
    {
        Assert.Null(EngineFolder.Find(folder!));
        Assert.False(EngineFolder.IsEngine(folder!));
    }

    [Fact]
    public void AFileIsNoEngine()
    {
        var file = _directory.Combine("file");
        File.WriteAllText(file, "");
        Assert.Null(EngineFolder.Find(file));
    }

    // It begins like the path of another PC. That no other PC is asked cannot be seen with one that is not there.
    [Fact]
    public void APathThatBeginsWithTwoSeparatorsIsNoEngineAlsoIfThereIsOne()
    {
        var engine = MakeEngine("engine");
        Assert.True(File.Exists(@"\\?\" + Path.Combine(engine, EngineFolder.RequiredFiles[0])));
        Assert.Null(EngineFolder.Find(@"\\?\" + engine));
        Assert.False(EngineFolder.IsEngine(@"\\?\" + engine));
    }

    [Fact]
    public void LinksAreNotFollowed()
    {
        var elsewhere = MakeEngine(@"elsewhere\a\b\engine");
        var search = Directory.CreateDirectory(_directory.Combine("search")).FullName;
        var link = Path.Combine(search, "link");
        using var whole = new FolderLink(link, elsewhere);
        Assert.Null(EngineFolder.Find(search));
        Assert.Null(EngineFolder.Find(link));
        Assert.False(EngineFolder.IsEngine(link));

        // Nor is an engine one that has a part of it elsewhere.
        var engine = MakeEngine("engine");
        Directory.Move(Path.Combine(engine, "assets"), _directory.Combine("assets"));
        using var part = new FolderLink(Path.Combine(engine, "assets"), _directory.Combine("assets"));
        Assert.True(File.Exists(Path.Combine(engine, @"assets\rmvpe\rmvpe.pt")));
        Assert.False(EngineFolder.IsEngine(engine));
    }

    [Fact]
    public void TheSearchEndsAfterSoManyFolders()
    {
        foreach (var number in Enumerable.Range(0, 60))
        {
            Directory.CreateDirectory(_directory.Combine($@"{number % 6}\{number}\deep"));
        }

        Assert.Equal(67, FolderSearch.Walk(_directory.Path, depth: 2, limit: 1000).Count());
        Assert.Equal(20, FolderSearch.Walk(_directory.Path, depth: 2, limit: 20).Count());
        Assert.Equal(3, FolderSearch.Walk(_directory.Path, depth: 2, limit: 3).Count());
    }

    private string MakeEngine(string place)
    {
        var engine = Path.TrimEndingDirectorySeparator(_directory.Combine(place));
        foreach (var file in EngineFolder.RequiredFiles.Append(@"assets\hubert_base\pytorch_model.bin"))
        {
            var path = Path.Combine(engine, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }

        return engine;
    }
}
