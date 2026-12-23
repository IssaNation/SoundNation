using System.Text.Json;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.Core.Tests.VoiceChanging;

public sealed class VoiceLibraryTests : IDisposable
{
    private const int ModelBytes = (3 << 20) + 5;

    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly List<string> _log = [];
    private readonly string _folder;
    private readonly VoiceLibrary _library;

    public VoiceLibraryTests()
    {
        _folder = _directory.Combine("Voices");
        _library = new(_folder, _log.Add) { FindFreeSpace = _ => long.MaxValue };
    }

    public void Dispose()
    {
        // Whatever happened, the log has nothing of the user's.
        Assert.All(_log, line => Assert.DoesNotContain("Secret", line, StringComparison.OrdinalIgnoreCase));
        Assert.All(_log, line => Assert.DoesNotContain(_directory.Path, line, StringComparison.OrdinalIgnoreCase));
        _directory.Dispose();
    }

    [Fact]
    public void AFolderThatIsNotThereHasNoVoices()
    {
        Assert.Empty(_library.Load());
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task AVoiceIsCopiedWithItsIndexAndWhatIsKnownAboutIt()
    {
        var voice = Voice(" Secret\u0007 ", index: 2 << 20) with { Origin = " A friend ", License = " MIT ", Tuning = new(99, -2, 0.25, 1) };
        var steps = new Steps();

        var stored = await _library.AddAsync(voice, steps, _cancellationToken);

        Assert.Equal(("Secret", "A friend", "MIT", new VoiceTuning(24, -2, 0.25, 1)), (stored.Name, stored.Origin, stored.License, stored.Tuning));
        Assert.Equal(ModelBytes + (2 << 20), stored.Bytes);
        Assert.Equal((Path.Combine(_folder, stored.Id, "voice.pth"), Path.Combine(_folder, stored.Id, "voice.index")), (stored.Model, stored.Index));
        Assert.Equal(await File.ReadAllBytesAsync(voice.Model, _cancellationToken), await File.ReadAllBytesAsync(stored.Model, _cancellationToken));
        Assert.Equal(await File.ReadAllBytesAsync(voice.Index!, _cancellationToken), await File.ReadAllBytesAsync(stored.Index!, _cancellationToken));
        Assert.Equal(["voice.index", "voice.json", "voice.pth"], FilesOf(stored));

        // Over both files, and never back.
        Assert.Equal(steps.Values.Order(), steps.Values);
        Assert.InRange(steps.Values[0], 0.0001, 0.5);
        Assert.Equal(1, steps.Values[^1]);

        // The originals are not needed any more.
        File.Delete(voice.Model);
        File.Delete(voice.Index!);
        Assert.Equal(stored, Assert.Single(new VoiceLibrary(_folder, _log.Add).Load()));
    }

    [Fact]
    public async Task ATakenNameGetsANumber()
    {
        var longest = new string('x', 60);
        var names = new List<string>();
        foreach (var name in new[] { "Anna", "ANNA", "anna", longest, longest + "x", "\u0001" })
        {
            names.Add((await _library.AddAsync(Voice(name), null, _cancellationToken)).Name);
        }

        Assert.Equal(["Anna", "ANNA (2)", "anna (3)", longest, longest[..56] + " (2)", "Voice"], names);
    }

    [Fact]
    public async Task VoicesThatAreCopiedAtTheSameTimeGetNamesOfTheirOwn()
    {
        var voices = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _library.AddAsync(Voice("Anna"), null, _cancellationToken)));
        Assert.Equal(["Anna", "Anna (2)", "Anna (3)", "Anna (4)", "Anna (5)"], voices.Select(voice => voice.Name).Order());
        Assert.Equal(5, _library.Load().Length);
    }

    [Theory]
    [InlineData(0)] // in the middle of the model
    [InlineData(4)] // in the middle of the index
    [InlineData(6)] // after the last piece
    public async Task WhatIsCancelledLeavesNothing(int step)
    {
        using var cancellation = new CancellationTokenSource();
        var steps = new Steps
        {
            Act = number =>
            {
                if (number == step)
                {
                    cancellation.Cancel();
                }
            },
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _library.AddAsync(Voice("Anna", index: 3 << 20), steps, cancellation.Token));
        Assert.Equal(step + 1, steps.Values.Count);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public async Task WhatFailsLeavesNothing()
    {
        var steps = new Steps { Act = _ => throw new IOException("The disk is gone.") };
        await Assert.ThrowsAsync<IOException>(() => _library.AddAsync(Voice("Anna"), steps, _cancellationToken));
        Assert.Single(steps.Values);
        var voice = Voice("Anna", index: 10);
        File.Delete(voice.Index!);
        await Assert.ThrowsAsync<FileNotFoundException>(() => _library.AddAsync(voice, null, _cancellationToken));
        await Assert.ThrowsAsync<IOException>(() => _library.AddAsync(Voice("Anna", model: 100), null, _cancellationToken));
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public async Task WithoutEnoughSpaceNothingIsCopied()
    {
        var asked = "";
        _library.FindFreeSpace = folder =>
        {
            asked = folder;
            return ModelBytes + (100L << 20) - 1;
        };
        await Assert.ThrowsAsync<IOException>(() => _library.AddAsync(Voice("Anna"), null, _cancellationToken));
        Assert.Equal(_folder, asked);
        Assert.False(Directory.Exists(_folder));

        _library.FindFreeSpace = _ => ModelBytes + (100L << 20);
        await _library.AddAsync(Voice("Anna"), null, _cancellationToken);
        _library.FindFreeSpace = _ => null;
        await _library.AddAsync(Voice("Anna"), null, _cancellationToken);
    }

    [Fact]
    public async Task HalfACopyIsNoVoiceAndIsDeletedLaterButNotWhileItIsCopied()
    {
        // As a crash leaves it, with everything there but the last name. And one that is not from here.
        var stored = await _library.AddAsync(Voice("Anna"), null, _cancellationToken);
        var crashed = Path.Combine(_folder, stored.Id + ".new");
        Directory.Move(Path.Combine(_folder, stored.Id), crashed);
        var foreign = Directory.CreateDirectory(Path.Combine(_folder, "mine.new")).FullName;

        var unfinished = new List<string>();
        var steps = new Steps
        {
            Act = _ =>
            {
                // From another object too, such as one that a page has made.
                Assert.Empty(_library.Load());
                Assert.Empty(new VoiceLibrary(_folder, _log.Add).Load());
                unfinished.Add(Assert.Single(Directory.GetDirectories(_folder), folder => folder != foreign));
            },
        };
        var bob = await _library.AddAsync(Voice("Bob"), steps, _cancellationToken);

        Assert.False(Directory.Exists(crashed));
        Assert.Equal(Path.Combine(_folder, bob.Id + ".new"), Assert.Single(unfinished.Distinct()));
        Assert.Empty(_log);
        Assert.Equal(bob, Assert.Single(_library.Load()));
        Assert.True(Directory.Exists(foreign));
    }

    [Fact]
    public async Task DamagedFoldersAreLeftOutAndStay()
    {
        var good = await _library.AddAsync(Voice("Good", index: 10), null, _cancellationToken);
        Action<string>[] damages =
        [
            folder => File.Delete(Path.Combine(folder, "voice.pth")),
            folder => File.WriteAllText(Path.Combine(folder, "voice.pth"), "short"),
            folder => File.Delete(Path.Combine(folder, "voice.json")),
            folder => File.WriteAllText(Path.Combine(folder, "voice.json"), "{ \"name\": "),
            folder => File.WriteAllText(Path.Combine(folder, "voice.json"), "null"),
            folder => File.WriteAllText(Path.Combine(folder, "voice.json"), "{}" + new string(' ', 64 << 10)),
        ];
        foreach (var damage in damages)
        {
            damage(Path.Combine(_folder, (await _library.AddAsync(Voice("Secret"), null, _cancellationToken)).Id));
        }

        Directory.CreateDirectory(Path.Combine(_folder, "something else"));
        await File.WriteAllTextAsync(Path.Combine(_folder, Guid.NewGuid().ToString("N")), "", _cancellationToken);

        Assert.Equal(good, Assert.Single(_library.Load()));
        Assert.Equal("Folders of voices that cannot be used: 6.", Assert.Single(_log));
        Assert.Equal(8, Directory.GetDirectories(_folder).Length);

        // Without its index it is still a voice.
        File.Delete(good.Index!);
        Assert.Equal(good with { Index = null, Bytes = ModelBytes }, Assert.Single(_library.Load()));
    }

    [Fact]
    public async Task ANameIsChangedAndNothingElse()
    {
        var anna = await _library.AddAsync(Voice("Anna"), null, _cancellationToken);
        await _library.AddAsync(Voice("Bob"), null, _cancellationToken);
        var file = Path.Combine(_folder, anna.Id, "voice.json");
        await File.WriteAllTextAsync(file, """{ "name": "Anna", "license": "CC0", "future": [ 1 ], "tuning": { "pitch": 2, "more": true } }""", _cancellationToken);

        _library.Rename(anna.Id, " Bella ");
        var renamed = _library.Load()[0];
        Assert.Equal(("Bella", "CC0", 2), (renamed.Name, renamed.License, renamed.Tuning.Pitch));
        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(file, _cancellationToken)))
        {
            Assert.Equal(1, json.RootElement.GetProperty("future")[0].GetInt32());
            Assert.True(json.RootElement.GetProperty("tuning").GetProperty("more").GetBoolean());
        }

        // Its own name is free for it.
        _library.Rename(anna.Id, "BELLA");
        Assert.Equal("BELLA", _library.Load()[0].Name);
        _library.Rename(anna.Id, "bob");
        Assert.Equal(["Bob", "bob (2)"], _library.Load().Select(voice => voice.Name));
        Assert.Throws<ArgumentException>(() => _library.Rename(anna.Id, " "));
        Assert.Equal(["voice.json", "voice.pth"], FilesOf(anna));
    }

    [Fact]
    public async Task ARemovedVoiceIsGone()
    {
        var anna = await _library.AddAsync(Voice("Anna"), null, _cancellationToken);
        var bob = await _library.AddAsync(Voice("Bob"), null, _cancellationToken);
        _library.Remove(anna.Id);
        Assert.Equal(bob, Assert.Single(_library.Load()));
        Assert.Equal([Path.Combine(_folder, bob.Id)], Directory.GetDirectories(_folder));
    }

    [Fact]
    public async Task AVoiceThatIsInUseStaysWhole()
    {
        var anna = await _library.AddAsync(Voice("Anna", index: 10), null, _cancellationToken);
        await using (new FileStream(anna.Model, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var exception = Record.Exception(() => _library.Remove(anna.Id));
            Assert.True(exception is IOException or UnauthorizedAccessException, exception?.ToString());
            Assert.Equal(anna, Assert.Single(_library.Load()));
        }

        _library.Remove(anna.Id);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(@"..\Outside")]
    [InlineData("OUTSIDE")] // its full path
    [InlineData("ID ")]
    [InlineData(" ID")]
    [InlineData("ID\\")]
    [InlineData("ID/.")]
    [InlineData("ID.new")]
    [InlineData(@"..\Voices\ID")]
    [InlineData("other")]
    [InlineData("LINK")]
    [InlineData("0123456789abcdef0123456789abcdef")]
    public async Task AnIdThatIsNotOfAVoiceIsRefused(string? id)
    {
        var anna = await _library.AddAsync(Voice("Anna"), null, _cancellationToken);

        // Like a voice in every way but its place.
        var outside = _directory.Combine("Outside");
        CopyFolder(Path.Combine(_folder, anna.Id), outside);
        CopyFolder(Path.Combine(_folder, anna.Id), Path.Combine(_folder, "other"));
        var link = Guid.NewGuid().ToString("N");
        using var folderLink = new FolderLink(Path.Combine(_folder, link), outside);
        id = id?.Replace("OUTSIDE", outside, StringComparison.Ordinal).Replace("ID", anna.Id, StringComparison.Ordinal).Replace("LINK", link, StringComparison.Ordinal);
        var before = State();

        Assert.Throws<IOException>(() => _library.Rename(id!, "Changed"));
        Assert.Throws<IOException>(() => _library.Remove(id!));

        Assert.Equal(before, State());
        Assert.Equal(anna, Assert.Single(_library.Load()));

        string[] State() => [.. Directory.GetFiles(_directory.Path, "voice.*", SearchOption.AllDirectories).Order().Select(file => $"{file} {new FileInfo(file).Length}")];
    }

    // What a crash leaves can only be a folder, but somebody may have put a link there. What it leads to stays.
    [Fact]
    public void ALinkAmongTheLeftoversIsDeletedWithoutWhatItLeadsTo()
    {
        Directory.CreateDirectory(_folder);
        var outside = Directory.CreateDirectory(_directory.Combine("Outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "file"), "");
        _ = new FolderLink(Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".new"), outside);
        Assert.Empty(_library.Load());
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
        Assert.True(File.Exists(Path.Combine(outside, "file")));
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
    }

    private string[] FilesOf(StoredVoice voice) => [.. Directory.GetFiles(Path.Combine(_folder, voice.Id)).Select(file => Path.GetFileName(file)).Order()];

    private NewVoice Voice(string name, int model = ModelBytes, int index = 0)
    {
        return new(name, Make(".pth", model), index == 0 ? null : Make(".index", index), VoiceTuning.Default);

        string Make(string extension, int size)
        {
            var content = new byte[size];
            new Random(size).NextBytes(content);
            var path = _directory.Combine(Guid.NewGuid().ToString("N") + extension);
            File.WriteAllBytes(path, content);
            return path;
        }
    }

    // At once and on the thread that copies, unlike Progress.
    private sealed class Steps : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public Action<int>? Act { get; init; }

        public void Report(double value)
        {
            Values.Add(value);
            Act?.Invoke(Values.Count - 1);
        }
    }
}
