using SoundNation.Core.Library;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Tests.Storage;

// What the settings use is covered by JsonSettingsStoreTests. These cover what the library adds.
public sealed class JsonDocumentStoreTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly string _path;
    private readonly string _previousPath;

    public JsonDocumentStoreTests()
    {
        _path = _directory.Combine("library.json");
        _previousPath = _path + ".bak";
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task EachSaveKeepsTheOneBeforeIt()
    {
        using var store = Open();

        await store.SaveAsync(Named("one"), _cancellationToken);
        Assert.False(File.Exists(_previousPath));
        await store.SaveAsync(Named("two"), _cancellationToken);
        await store.SaveAsync(Named("three"), _cancellationToken);

        Assert.Equal("three", NameIn((await store.LoadAsync(_cancellationToken)).Document));
        Assert.Equal("two", NameIn((await store.ReadPreviousCopyAsync(_cancellationToken)).Document));
        Assert.Equal([_path, _previousPath], Directory.GetFiles(_directory.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AfterACrashBetweenTheTwoRenamesThePreviousSaveIsUsedAndWrittenBack()
    {
        await SaveAsync("one", "two");

        // The state on disk between the renames: the file is the previous copy, and the new one is
        // still under its temporary name.
        File.Move(_path, _previousPath, overwrite: true);
        await File.WriteAllTextAsync(_path + ".0123.tmp", "{}", _cancellationToken);
        using var store = Open();
        var load = await store.LoadAsync(_cancellationToken);

        Assert.Equal(DocumentLoadOutcome.RecoveredFromPreviousCopy, load.Outcome);
        Assert.Equal("two", NameIn(load.Document));
        Assert.Null(load.KeptAs);
        Assert.False(load.NeedsSave);
        Assert.True(File.Exists(_path));
        Assert.True(File.Exists(_previousPath));
        Assert.Equal(DocumentLoadOutcome.Loaded, (await store.LoadAsync(_cancellationToken)).Outcome);
    }

    [Theory]
    [InlineData("{ \"schemaVersion\": 1, \"sounds\": [")]
    [InlineData("")]
    [InlineData("\0\0\0\0")]
    [InlineData("null")]
    public async Task AnUnreadableFileIsKeptAndThePreviousCopyUsed(string broken)
    {
        await SaveAsync("one", "two");
        await File.WriteAllTextAsync(_path, broken, _cancellationToken);
        using var store = Open();

        var load = await store.LoadAsync(_cancellationToken);

        Assert.Equal(DocumentLoadOutcome.RecoveredFromPreviousCopy, load.Outcome);
        Assert.Equal("one", NameIn(load.Document));
        Assert.Equal(broken, await File.ReadAllTextAsync(load.KeptAs!, _cancellationToken));
        Assert.Equal("one", NameIn((await store.LoadAsync(_cancellationToken)).Document));
    }

    [Fact]
    public async Task WhenBothFilesAreUnreadableBothAreKeptAndTheDocumentIsReset()
    {
        await File.WriteAllTextAsync(_path, "broken main", _cancellationToken);
        await File.WriteAllTextAsync(_previousPath, "broken copy", _cancellationToken);
        using var store = Open();

        var load = await store.LoadAsync(_cancellationToken);
        await store.SaveAsync(Named("new"), _cancellationToken);
        await store.SaveAsync(Named("newer"), _cancellationToken);

        Assert.Equal(DocumentLoadOutcome.Reset, load.Outcome);
        Assert.Empty(load.Document.Sounds);
        var kept = Directory.GetFiles(_directory.Path, "*.unreadable-*");
        Assert.Equal(2, kept.Length);
        Assert.Equal(["broken copy", "broken main"], kept.Select(File.ReadAllText).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ADocumentOnlyNewerBuildsMaySaveIsLeftAlone()
    {
        const string Newer = """{ "schemaVersion": 2, "minimumWriterVersion": 2, "sounds": [], "boards": [] }""";
        await File.WriteAllTextAsync(_path, Newer, _cancellationToken);
        using var store = Open();

        var load = await store.LoadAsync(_cancellationToken);

        Assert.Equal(DocumentLoadOutcome.Loaded, load.Outcome);
        Assert.True(store.IsReadOnly);
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(load.Document, _cancellationToken));
        Assert.Equal(Newer, await File.ReadAllTextAsync(_path, _cancellationToken));
        Assert.Equal([_path], Directory.GetFiles(_directory.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewerDocumentThisBuildCannotEvenReadIsNotTakenForABrokenOne(bool isPreviousCopy)
    {
        // As after going back to an older release once a later one changed what "sounds" looks like.
        const string Newer = """{ "schemaVersion": 3, "minimumWriterVersion": 3, "sounds": { "byId": {} } }""";
        var path = isPreviousCopy ? _previousPath : _path;
        await File.WriteAllTextAsync(path, Newer, _cancellationToken);
        using var store = Open();

        var load = await store.LoadAsync(_cancellationToken);

        Assert.Equal(DocumentLoadOutcome.NewerVersion, load.Outcome);
        Assert.True(store.IsReadOnly);
        Assert.Equal(Newer, await File.ReadAllTextAsync(path, _cancellationToken));
        Assert.Equal([path], Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task AFileThatIsTooLargeIsLeftAlone()
    {
        await using (var large = File.Create(_path))
        {
            large.SetLength(LibraryJson.MaxFileBytes + 1);
        }

        using var store = Open();
        var load = await store.LoadAsync(_cancellationToken);

        Assert.Equal(DocumentLoadOutcome.TooLarge, load.Outcome);
        Assert.True(store.IsReadOnly);
        Assert.Equal([_path], Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task ADocumentThatCouldNotBeReadAgainIsNotSaved()
    {
        await SaveAsync("one", "two");
        using var store = Open();
        var tooLarge = new string('x', (int)(LibraryJson.MaxFileBytes / 64));

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(
            new() { Sounds = [.. Enumerable.Range(0, 64).Select(_ => new Sound { Name = tooLarge })] },
            _cancellationToken));

        Assert.Equal("two", NameIn((await store.LoadAsync(_cancellationToken)).Document));
        Assert.Equal([_path, _previousPath], Directory.GetFiles(_directory.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AReadOnlyStoreRecoversInMemoryOnly()
    {
        await SaveAsync("one", "two");
        await File.WriteAllTextAsync(_path, "broken", _cancellationToken);
        using var store = LibraryJson.CreateStore(_path, readOnly: true);

        var load = await store.LoadAsync(_cancellationToken);

        Assert.Equal("one", NameIn(load.Document));
        Assert.Null(load.KeptAs);
        Assert.Equal("broken", await File.ReadAllTextAsync(_path, _cancellationToken));
        Assert.Equal(2, Directory.GetFiles(_directory.Path).Length);
    }

    [Fact]
    public async Task ASaveWaitsForAProgramThatHoldsTheFileForAMoment()
    {
        await SaveAsync("one");
        using var store = Open();
        var holder = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);

        var save = store.SaveAsync(Named("two"), _cancellationToken);
        await Task.Delay(20, _cancellationToken);
        await holder.DisposeAsync();
        await save;

        Assert.Equal("two", NameIn((await store.LoadAsync(_cancellationToken)).Document));
    }

    [Fact]
    public async Task ASaveThatCannotReplaceTheFileFailsAndLeavesItAsItWas()
    {
        await SaveAsync("one", "two");
        using var store = Open();
        await using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => store.SaveAsync(Named("three"), _cancellationToken));
        }

        Assert.Equal("two", NameIn((await store.LoadAsync(_cancellationToken)).Document));
        Assert.Equal("one", NameIn((await store.ReadPreviousCopyAsync(_cancellationToken)).Document));
        Assert.Equal([_path, _previousPath], Directory.GetFiles(_directory.Path).Order(StringComparer.Ordinal));
    }

    private static LibraryDocument Named(string name) => new() { Sounds = [new() { Id = SoundId.New(), Name = name }] };

    private static string NameIn(LibraryDocument? document) => Assert.Single(document!.Sounds).Name;

    private JsonDocumentStore<LibraryDocument> Open() => LibraryJson.CreateStore(_path, readOnly: false);

    private async Task SaveAsync(params string[] names)
    {
        using var store = Open();
        foreach (var name in names)
        {
            await store.SaveAsync(Named(name), _cancellationToken);
        }
    }
}
