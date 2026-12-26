using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging.Fetching;

public sealed class EngineInstallerTests : IDisposable
{
    private const string Site = "runtime/Lib/site-packages";

    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly FakeServer _server = new();
    private readonly HttpClient _client;
    private readonly string _home;
    private readonly byte[] _library = FileFetcherTests.MakeContent(300_000);
    private readonly EngineList _list;
    private readonly List<string> _compiled = [];
    private Action? _duringCompile;

    public EngineInstallerTests()
    {
        _client = new(_server);
        _home = _directory.Combine("VoiceEngine");
        _list = FakeEngine.CreateList(_server, _library);
    }

    private string Engine => Path.Combine(_home, "engine");

    private string Unfinished => Path.Combine(_home, "engine.new");

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task TheEngineIsPutTogether()
    {
        var installer = Create();
        var progress = new List<InstallProgress>();
        Assert.Equal(InstallState.None, installer.Look());

        var engine = await installer.InstallAsync(progress.Add, _cancellationToken);

        Assert.Equal(Engine, engine);
        Assert.Equal(InstallState.Finished, installer.Look());
        Assert.True(EngineFolder.IsEngine(engine));
        Assert.Equal(_library, File.ReadAllBytes(Path.Combine(engine, @"runtime\Lib\site-packages\library\library.dll")));
        Assert.True(File.Exists(Path.Combine(engine, @"runtime\Lib\site-packages\library.libs\b.dll")));
        Assert.False(Directory.Exists(Path.Combine(engine, @"runtime\Lib\site-packages\library\tests")));
        Assert.False(File.Exists(Path.Combine(engine, @"runtime\Lib\site-packages\library\more\a.lib")));
        Assert.Equal("python312.zip\n.\nLib\\site-packages\n", ReadPathFile(engine));
        Assert.Equal(["engine", "soundnation-engine-files.txt", EngineInstaller.MarkerFileName], List(_home));
        Assert.Equal(_home, EngineInstaller.FindHome(engine));

        // While it compiled, nothing that was downloaded could be loaded but Python itself.
        Assert.Equal(["python312.zip\n.\n"], _compiled);
        Assert.Equal(new(InstallStep.Finishing, 0, 0), progress[^1]);
        Assert.Equal(new(InstallStep.Downloading, _list.DownloadBytes, _list.DownloadBytes), progress[^2]);
        Assert.Equal(progress.SkipLast(1).Select(step => step.Done).Order(), progress.SkipLast(1).Select(step => step.Done));
    }

    [Fact]
    public async Task WhatIsFinishedIsNotFetchedAgain()
    {
        // The connection is gone in the middle of the third part.
        _server.Instead = (request, _) => request.RequestUri!.AbsolutePath == "/infer/rtrvc.py" ? new(System.Net.HttpStatusCode.NotFound) : null;
        var exception = await Assert.ThrowsAsync<FetchException>(() => Create().InstallAsync(null, _cancellationToken));
        Assert.Equal(FetchProblem.Gone, exception.Problem);
        Assert.Equal(InstallState.Unfinished, Create().Look());
        Assert.False(Directory.Exists(Engine));
        Assert.Equal(_list.Parts[0].Size + _list.Parts[1].Size, Create().GetDownloadedBytes());
        Assert.True(Create().GetNeededBytes() < Create(home: _directory.Combine("Other")).GetNeededBytes());

        _server.Instead = null;
        _server.Requests.Clear();
        await Create().InstallAsync(null, _cancellationToken);

        Assert.Equal(_list.Parts.Skip(2).Select(part => part.File), _server.Requests.Select(request => request.Name));
        Assert.True(EngineFolder.IsEngine(Engine));
    }

    [Fact]
    public async Task ItGoesOnAfterItWasStoppedWhileUnpacking()
    {
        // As after the power was lost: the archive is there, and a part of what is in it.
        var installer = Create();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => installer.InstallAsync(
            step =>
            {
                if (step.Done == _list.Parts[0].Size)
                {
                    cancellation.Cancel();
                }
            },
            cancellation.Token));
        Assert.Equal(InstallState.Unfinished, installer.Look());
        var half = Path.Combine(Unfinished, @"runtime\Lib\site-packages\library\library.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(half)!);
        File.WriteAllBytes(half, new byte[400_000]);
        _server.Requests.Clear();

        // What is there already needs no space any more: neither the archive nor what is unpacked of it.
        Assert.InRange(installer.GetNeededBytes() - (1L << 30), 0, 10_000);

        await installer.InstallAsync(null, _cancellationToken);

        Assert.Equal(_library, File.ReadAllBytes(Path.Combine(Engine, @"runtime\Lib\site-packages\library\library.dll")));
        Assert.DoesNotContain(_server.Requests, request => request.Name == "library.whl");
    }

    [Fact]
    public async Task ACompleteEngineIsNotFetchedAgain()
    {
        await Create().InstallAsync(null, _cancellationToken);
        _server.Requests.Clear();

        Assert.Equal(Engine, await Create().InstallAsync(null, _cancellationToken));

        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task WhatWasBegunWithAnotherListIsNotUsed()
    {
        _duringCompile = () => throw new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().InstallAsync(null, _cancellationToken));
        var old = Path.Combine(Unfinished, "old.txt");
        File.WriteAllText(old, "old");
        _duringCompile = null;
        var other = _list with { Id = "engine-2" };
        Assert.Equal(0, Create(other).GetDownloadedBytes());
        _server.Requests.Clear();

        await Create(other).InstallAsync(null, _cancellationToken);

        Assert.Equal(_list.Parts.Length, _server.Requests.Count);
        Assert.False(File.Exists(Path.Combine(Engine, "old.txt")));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("a/../../../../../outside.txt")]
    [InlineData("C:/outside.txt")]
    [InlineData("/outside.txt")]
    [InlineData("a.txt:hidden")]
    public async Task NothingIsUnpackedAnywhereElse(string name)
    {
        var list = _list with { Parts = [FakeEngine.AddArchive(_server, "bad.whl", Site, 1, (name, [1])), .. _list.Parts] };

        var exception = await Assert.ThrowsAsync<FetchException>(() => Create(list).InstallAsync(null, _cancellationToken));

        Assert.Equal(FetchProblem.Disk, exception.Problem);
        Assert.Empty(Directory.GetFiles(_directory.Path, "outside*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Unfinished, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(299_999)]
    [InlineData(300_001)]
    public async Task AnArchiveOfAnotherSizeIsRefused(int size)
    {
        var list = _list with { Parts = [FakeEngine.AddArchive(_server, "bad.whl", Site, size, ("a.dll", _library))] };

        var exception = await Assert.ThrowsAsync<FetchException>(() => Create(list).InstallAsync(null, _cancellationToken));

        Assert.Equal(FetchProblem.Disk, exception.Problem);
        Assert.False(Directory.Exists(Engine));
    }

    [Fact]
    public async Task ItNeedsEnoughSpace()
    {
        var installer = Create();
        var packed = _list.Parts[0].Size;

        // The first archive with what is in it; everything after that is far smaller.
        Assert.Equal((1L << 30) + packed + 300_003, installer.GetNeededBytes());
        installer.FindFreeSpace = _ => installer.GetNeededBytes() - 1;

        var exception = await Assert.ThrowsAsync<FetchException>(() => installer.InstallAsync(null, _cancellationToken));

        Assert.Equal(FetchProblem.DiskFull, exception.Problem);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task AFolderWithOtherThingsIsLeftAlone()
    {
        Directory.CreateDirectory(Unfinished);
        File.WriteAllText(Path.Combine(Unfinished, "mine.txt"), "mine");

        var exception = await Assert.ThrowsAsync<FetchException>(() => Create().InstallAsync(null, _cancellationToken));
        EngineInstaller.Delete(_home);

        Assert.Equal(FetchProblem.Disk, exception.Problem);
        Assert.Equal(["engine.new"], List(_home));
        Assert.True(File.Exists(Path.Combine(Unfinished, "mine.txt")));
    }

    [Fact]
    public async Task AnEngineThatLacksAFileIsFetchedAgain()
    {
        // A virus scanner has taken it away.
        _duringCompile = () => File.Delete(Path.Combine(Unfinished, @"infer\rtrvc.py"));
        var exception = await Assert.ThrowsAsync<FetchException>(() => Create().InstallAsync(null, _cancellationToken));
        Assert.Equal(FetchProblem.Disk, exception.Problem);
        Assert.Equal(InstallState.Unfinished, Create().Look());
        _duringCompile = null;

        await Create().InstallAsync(null, _cancellationToken);

        Assert.True(EngineFolder.IsEngine(Engine));
    }

    [Fact]
    public async Task DeletingLeavesNothingBehind()
    {
        var installer = Create();
        await installer.InstallAsync(null, _cancellationToken);

        EngineInstaller.Delete(_home);
        EngineInstaller.Delete(_home);

        Assert.False(Directory.Exists(_home));
        Assert.Equal(InstallState.None, installer.Look());
    }

    [Fact]
    public async Task DeletingLeavesWhatIsNotFromHere()
    {
        var installer = Create();
        await installer.InstallAsync(null, _cancellationToken);
        File.WriteAllText(Path.Combine(_home, "mine.txt"), "mine");

        EngineInstaller.Delete(_home);

        Assert.Equal(["mine.txt"], List(_home));
    }

    [Fact]
    public async Task FilesThatTheUserPutIntoTheEngineAreKept()
    {
        var installer = Create();
        for (var time = 0; time < 2; time++)
        {
            await installer.InstallAsync(null, _cancellationToken);
            Directory.CreateDirectory(Path.Combine(Engine, @"assets\weights"));
            File.WriteAllText(Path.Combine(Engine, @"assets\weights\mine.pth"), $"mine {time}");
            File.WriteAllText(Path.Combine(Engine, @"infer\rtrvc.cpython-312.pyc"), "from Python");

            EngineInstaller.Delete(_home);

            // It is no hindrance for the next engine.
            Assert.Equal(PlaceProblem.None, EnginePlace.Look(installer, _list with { LongestPath = 1 }, [], _ => "NTFS").Problem);
        }

        Assert.Equal(["Your files", "Your files 2"], List(_home));
        Assert.Equal("mine 0", File.ReadAllText(Path.Combine(_home, @"Your files\assets\weights\mine.pth")));
        Assert.Equal("mine 1", File.ReadAllText(Path.Combine(_home, @"Your files 2\assets\weights\mine.pth")));
        Assert.Equal(2, Directory.EnumerateFiles(_home, "*", SearchOption.AllDirectories).Count());
    }

    [Fact]
    public async Task ACrashBeforeTheFirstNoteIsCompleteIsNoHindrance()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(Path.Combine(_home, EngineInstaller.MarkerFileName + ".new"), "{");

        await Create().InstallAsync(null, _cancellationToken);

        Assert.Equal(InstallState.Finished, Create().Look());
    }

    [Fact]
    public async Task DeletingDoesNotGoThroughALink()
    {
        var installer = Create();
        await installer.InstallAsync(null, _cancellationToken);
        var other = _directory.Combine("Other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "mine.txt"), "mine");
        _ = new FolderLink(Path.Combine(Engine, "link"), other);
        _ = new FolderLink(Path.Combine(_home, "download"), other);

        EngineInstaller.Delete(_home);

        Assert.True(File.Exists(Path.Combine(other, "mine.txt")));
        Assert.False(Directory.Exists(_home));
    }

    [Fact]
    public async Task WhatIsInUseCanBeDeletedLater()
    {
        var installer = Create();
        await installer.InstallAsync(null, _cancellationToken);
        using (File.Open(Path.Combine(Engine, @"runtime\python.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var exception = Assert.Throws<FetchException>(() => EngineInstaller.Delete(_home));
            Assert.Equal(FetchProblem.Disk, exception.Problem);
        }

        EngineInstaller.Delete(_home);

        Assert.False(Directory.Exists(_home));
    }

    [Fact]
    public async Task ANoteThatSomebodyElseHasOpenCostsNothing()
    {
        _server.Instead = (request, _) => request.RequestUri!.AbsolutePath == "/infer/rtrvc.py" ? new(System.Net.HttpStatusCode.NotFound) : null;
        await Assert.ThrowsAsync<FetchException>(() => Create().InstallAsync(null, _cancellationToken));
        _server.Instead = null;
        _server.Requests.Clear();
        using (File.Open(Path.Combine(_home, EngineInstaller.MarkerFileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(InstallState.Unfinished, Create().Look());
            Assert.Equal(FetchProblem.Disk, (await Assert.ThrowsAsync<FetchException>(() => Create().InstallAsync(null, _cancellationToken))).Problem);
            Assert.Empty(_server.Requests);
        }

        await Create().InstallAsync(null, _cancellationToken);
        Assert.Equal(_list.Parts.Length - 2, _server.Requests.Count);
    }

    [Fact]
    public async Task ADamagedNoteStillSaysWhoseFolderItIs()
    {
        var installer = Create();
        await installer.InstallAsync(null, _cancellationToken);
        File.WriteAllText(Path.Combine(_home, EngineInstaller.MarkerFileName), "not JSON");
        Assert.Equal(InstallState.Finished, installer.Look());

        EngineInstaller.Delete(_home);

        Assert.False(Directory.Exists(_home));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Tools\RVC")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\engine")]
    public void AnEngineOfTheUsersHasNoHome(string? engine) => Assert.Null(EngineInstaller.FindHome(engine));

    [Fact]
    public void AChosenFolderGetsAFolderOfItsOwn()
    {
        Assert.Equal(_directory.Combine("SoundNation voice engine"), EngineInstaller.GetHomeIn(_directory.Path));
        File.WriteAllText(_directory.Combine(EngineInstaller.MarkerFileName), "{}");
        Assert.Equal(_directory.Path, EngineInstaller.GetHomeIn(_directory.Path));
    }

    [Theory]
    [InlineData(PlaceProblem.None)]
    [InlineData(PlaceProblem.NotNtfs)]
    [InlineData(PlaceProblem.Synchronized)]
    [InlineData(PlaceProblem.PathTooLong)]
    [InlineData(PlaceProblem.NotEmpty)]
    [InlineData(PlaceProblem.DiskFull)]
    public void APlaceIsLookedAtBefore(PlaceProblem problem)
    {
        var list = _list with { LongestPath = problem == PlaceProblem.PathTooLong ? 259 : 1 };
        var installer = Create(list);
        installer.FindFreeSpace = _ => installer.GetNeededBytes() - (problem == PlaceProblem.DiskFull ? 1 : 0);
        if (problem == PlaceProblem.NotEmpty)
        {
            Directory.CreateDirectory(Path.Combine(_home, "mine"));
        }

        var place = EnginePlace.Look(installer, list, [null, problem == PlaceProblem.Synchronized ? _directory.Path.ToUpperInvariant() + @"\" : _directory.Path + "2"], _ => problem == PlaceProblem.NotNtfs ? "exFAT" : "NTFS");

        Assert.Equal(problem, place.Problem);
        Assert.Equal(_home, place.Home);
        Assert.Equal(installer.GetNeededBytes(), place.NeededBytes);
    }

    [Fact]
    public void APlaceOnAnotherPCIsNone() =>
        Assert.Equal(PlaceProblem.NotOnThisPC, EnginePlace.Look(Create(home: @"\\server\share\engine"), _list, [], _ => "NTFS").Problem);

    private static string[] List(string folder) => [.. Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    private static string ReadPathFile(string engine) => File.ReadAllText(Path.Combine(engine, @"runtime\python312._pth"));

    private EngineInstaller Create(EngineList? list = null, string? home = null) => new(home ?? _home, list ?? _list, new(_client, new ImpatientTime()), (engine, _) =>
    {
        _compiled.Add(ReadPathFile(engine));
        _duringCompile?.Invoke();
        return Task.CompletedTask;
    })
    {
        FindFreeSpace = _ => long.MaxValue,
    };
}
