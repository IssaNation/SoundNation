using System.Text.Json;
using System.Text.Json.Nodes;
using SoundNation.Core.Settings;
using SoundNation.Core.Storage;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Settings;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    // The window's thread must not wait for a disk: the microphone is silenced after it has asked for a save.
    [Fact]
    public async Task NothingIsDoneOnTheThreadThatAsks()
    {
        var threads = new List<int>();
        using var store = new JsonDocumentStore<AppSettings>(_directory.Combine("settings.json"), SettingsJsonContext.Default.AppSettings, new()
        {
            CreateDefault = () =>
            {
                threads.Add(Environment.CurrentManagedThreadId);
                return new();
            },
            CreateReset = () => new(),
            Upgrade = read => read ?? new(),
        });
        var asked = new TaskCompletionSource<Task>();
        var thread = new Thread(() => asked.SetResult(Task.WhenAll(
            store.LoadAsync(_cancellationToken),
            store.UpdateAsync(settings => settings with { LowImpactMode = true }, cancellationToken: _cancellationToken))));
        thread.Start();
        await await asked.Task;
        thread.Join();

        Assert.Equal(2, threads.Count);
        Assert.DoesNotContain(thread.ManagedThreadId, threads);
    }

    // Such as a virus scanner, which takes the file as soon as the store has closed it and lets go before the save.
    [Fact]
    public async Task AFileThatIsLockedRightAfterItWasReadIsStillKnown()
    {
        var path = _directory.Combine("settings.json");
        FileStream? scanner = null;
        using var store = new JsonDocumentStore<AppSettings>(path, SettingsJsonContext.Default.AppSettings, new()
        {
            CreateDefault = () => new(),
            CreateReset = () => new(),
            Upgrade = read => read ?? new(),
            CanSave = _ =>
            {
                scanner = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return true;
            },
        });
        await store.UpdateAsync(settings => settings, cancellationToken: _cancellationToken);
        var saved = await store.UpdateAsync(
            settings => settings,
            settings =>
            {
                scanner!.Dispose();
                return settings with { LowImpactMode = true };
            },
            _cancellationToken);
        Assert.True(saved.LowImpactMode);
    }

    [Fact]
    public async Task LoadReturnsDefaultsWhenNothingWasSaved()
    {
        using var store = new JsonSettingsStore(_directory.Combine(Path.Combine("missing-folder", "settings.json")));

        var settings = await store.LoadAsync(_cancellationToken);

        Assert.Equal(new AppSettings(), settings);
        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
    }

    [Fact]
    public async Task SaveThenLoadRoundTripsTheSettings()
    {
        using var store = new JsonSettingsStore(_directory.Combine(Path.Combine("new-folder", "settings.json")));

        await store.SaveAsync(new AppSettings { LowImpactMode = true }, _cancellationToken);
        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.True(loaded.LowImpactMode);
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public async Task SaveWritesTheSchemaVersionAndCamelCaseKeys()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);

        await store.SaveAsync(new AppSettings { LowImpactMode = true }, _cancellationToken);

        var json = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!.AsObject();
        Assert.Equal(AppSettings.CurrentSchemaVersion, (int)json["schemaVersion"]!);
        Assert.True((bool)json["lowImpactMode"]!);
    }

    [Fact]
    public async Task UnknownKeysSurviveALoadAndSave()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """
            {
              "schemaVersion": 1,
              "lowImpactMode": false,
              "futureFeature": { "enabled": true, "level": 3 },
              "futureList": [1, 2, 3]
            }
            """,
            _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);
        await store.SaveAsync(loaded with { LowImpactMode = true }, _cancellationToken);

        var json = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!.AsObject();
        Assert.True((bool)json["lowImpactMode"]!);
        Assert.True((bool)json["futureFeature"]!["enabled"]!);
        Assert.Equal(3, (int)json["futureFeature"]!["level"]!);
        Assert.Equal(3, json["futureList"]!.AsArray().Count);
    }

    [Fact]
    public async Task ADocumentFromANewerBuildKeepsItsSchemaVersion()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 99, "lowImpactMode": true }""", _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);
        await store.SaveAsync(loaded, _cancellationToken);

        Assert.Equal(99, loaded.SchemaVersion);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!.AsObject();
        Assert.Equal(99, (int)json["schemaVersion"]!);
    }

    [Fact]
    public async Task ADocumentWithoutASchemaVersionIsReadAsTheOldestVersionAndMigrated()
    {
        const string Unversioned = """{ "lowImpactMode": true }""";

        // Read as 0, older than every versioned document, so a migration added later runs on it.
        Assert.Equal(0, JsonSerializer.Deserialize(Unversioned, SettingsJsonContext.Default.AppSettings)!.SchemaVersion);

        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, Unversioned, _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.True(loaded.LowImpactMode);
    }

    [Fact]
    public async Task CommentsAndTrailingCommasFromHandEditsAreAccepted()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """
            {
              // edited by hand
              "lowImpactMode": true,
            }
            """,
            _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.True(loaded.LowImpactMode);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("{ \"name\": \"Off\", \"nested\": [ 1, 2 ] }")]
    public async Task AnInvalidValueInALargeDocumentChangesOnlyItself(string mode)
    {
        // More than is read at once, on both sides of the value.
        var path = _directory.Combine("settings.json");
        var filler = new string('x', 100_000);
        await File.WriteAllTextAsync(
            path,
            $$"""{ "schemaVersion": 1, "before": "{{filler}}", "updates": { "mode": {{mode}} }, "lowImpactMode": true, "after": "{{filler}}" }""",
            _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.True(loaded.LowImpactMode);
        Assert.Equal(UpdateMode.Off, loaded.Updates.Mode);
        Assert.Empty(UnreadableCopies());
    }

    [Fact]
    public async Task AnUnreadableDocumentIsKeptAsideAndTheSettingsAreReset()
    {
        var path = _directory.Combine("settings.json");
        const string Broken = "{ \"lowImpactMode\": tru";
        await File.WriteAllTextAsync(path, Broken, _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        // The defaults, saved in place of the unreadable document.
        var reset = new AppSettings();
        Assert.Equal(reset, loaded);
        using var nextStart = new JsonSettingsStore(path);
        Assert.Equal(reset, await nextStart.LoadAsync(_cancellationToken));
        var copy = Assert.Single(UnreadableCopies());
        Assert.Equal(copy, store.UnreadableCopyPath);
        Assert.Matches(@"settings\.json\.unreadable-\d{8}T\d{6}Z$", copy);
        Assert.Equal(Broken, await File.ReadAllTextAsync(copy, _cancellationToken));
    }

    [Fact]
    public async Task AnUnreadableDocumentNeverReplacesACopyKeptEarlier()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);

        // Twice within the same second, so the time alone would give both copies the same name.
        await File.WriteAllTextAsync(path, "first broken", _cancellationToken);
        var first = await store.LoadAsync(_cancellationToken);
        var firstCopy = store.UnreadableCopyPath;
        await File.WriteAllTextAsync(path, "second broken", _cancellationToken);
        var second = await store.LoadAsync(_cancellationToken);
        var secondCopy = store.UnreadableCopyPath;

        Assert.Null(first.Updates.Mode);
        Assert.Null(second.Updates.Mode);
        Assert.Equal(2, UnreadableCopies().Length);
        Assert.NotEqual(firstCopy, secondCopy);
        Assert.Equal("first broken", await File.ReadAllTextAsync(firstCopy!, _cancellationToken));
        Assert.Equal("second broken", await File.ReadAllTextAsync(secondCopy!, _cancellationToken));
    }

    [Fact]
    public async Task AResetDuringARunIsReportedOnceWithWhereTheDocumentWasKept()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        var reported = new List<string>();
        store.SettingsReset += (_, keptAs) => reported.Add(keptAs);
        await store.SaveAsync(new AppSettings { LowImpactMode = true }, _cancellationToken);
        _ = await store.LoadAsync(_cancellationToken);
        Assert.Empty(reported);

        // A hand edit breaks the file while the program runs. The next load finds it, and
        // the load after that reads the saved reset.
        await File.WriteAllTextAsync(path, "first broken", _cancellationToken);
        _ = await store.LoadAsync(_cancellationToken);
        _ = await store.LoadAsync(_cancellationToken);

        var first = Assert.Single(reported);
        Assert.Equal("first broken", await File.ReadAllTextAsync(first, _cancellationToken));

        // Broken again; this time a change from the Settings page finds it.
        await File.WriteAllTextAsync(path, "second broken", _cancellationToken);
        var updated = await store.UpdateAsync(current => current with { CloseToTray = true }, _cancellationToken);
        _ = await store.LoadAsync(_cancellationToken);

        Assert.Null(updated.Updates.Mode);
        Assert.Equal(2, reported.Count);
        Assert.Equal(store.UnreadableCopyPath, reported[1]);
        Assert.Equal("second broken", await File.ReadAllTextAsync(reported[1], _cancellationToken));
        Assert.Equal(reported.Order(StringComparer.Ordinal), UnreadableCopies().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AResetIsReportedOnlyOnceTheStoreIsFreeAgain()
    {
        // A handler that uses the store would wait forever for the lock if the report came under it;
        // the time limit turns that into a failure instead of a hung test.
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, "not json", _cancellationToken);
        using var store = new JsonSettingsStore(path);
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
        giveUp.CancelAfter(TimeSpan.FromSeconds(30));
        AppSettings? seenByHandler = null;
        store.SettingsReset += (_, _) => seenByHandler = store.LoadAsync(giveUp.Token).GetAwaiter().GetResult();

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Null(loaded.Updates.Mode);
        Assert.Equal(loaded, seenByHandler);
    }

    [Fact]
    public async Task UnknownKeysSurviveALoadAndSaveInEverySection()
    {
        // Every value is set, so that every section is an object in the document. A section added
        // later needs [JsonExtensionData] of its own, or this test fails once it is set here.
        var path = _directory.Combine("settings.json");
        var everything = new AppSettings
        {
            LowImpactMode = true,
            CloseToTray = true,
            Updates = new() { Mode = UpdateMode.Automatic, Channel = UpdateChannel.Beta, LastCheckUtc = DateTimeOffset.UnixEpoch },
        };
        using (var writer = new JsonSettingsStore(path))
        {
            await writer.SaveAsync(everything, _cancellationToken);
        }

        var document = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!.AsObject();
        var sections = Sections(document, []).ToList();
        foreach (var (_, section) in sections)
        {
            section["fromANewerBuild"] = new JsonObject { ["level"] = 3, ["list"] = new JsonArray(1, 2) };
        }

        await File.WriteAllTextAsync(path, document.ToJsonString(), _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);
        await store.SaveAsync(loaded with { LowImpactMode = false }, _cancellationToken);

        Assert.True(loaded.CloseToTray);
        Assert.Equal(everything.Updates.LastCheckUtc, loaded.Updates.LastCheckUtc);
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!;
        Assert.True(sections.Count >= 2, "The document has the root and the updates section.");
        foreach (var (sectionPath, _) in sections)
        {
            var section = sectionPath.Aggregate(saved, (node, key) => node[key]!);
            Assert.Equal(3, (int)section["fromANewerBuild"]!["level"]!);
            Assert.Equal(2, section["fromANewerBuild"]!["list"]!.AsArray().Count);
        }
    }

    [Fact]
    public async Task SaveReplacesThePreviousDocumentAndLeavesNoTemporaryFiles()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);

        await store.SaveAsync(new AppSettings { LowImpactMode = true }, _cancellationToken);
        await store.SaveAsync(new AppSettings { LowImpactMode = false }, _cancellationToken);

        Assert.False((await store.LoadAsync(_cancellationToken)).LowImpactMode);
        Assert.Equal([path], Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task ACancelledSaveKeepsThePreviousDocument()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(new AppSettings { LowImpactMode = true }, _cancellationToken);
        var before = await File.ReadAllTextAsync(path, _cancellationToken);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.SaveAsync(new AppSettings { LowImpactMode = false }, cancelled.Token));

        Assert.Equal(before, await File.ReadAllTextAsync(path, _cancellationToken));
        Assert.Equal([path], Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task ConcurrentSavesAllCompleteAndLeaveOneValidDocument()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(
            i => store.SaveAsync(new AppSettings { LowImpactMode = i % 2 == 0 }, _cancellationToken)));

        _ = await store.LoadAsync(_cancellationToken);
        Assert.Equal([path], Directory.GetFiles(_directory.Path));
    }

    // Every object in the document, with the keys that lead to it from the root.
    private static IEnumerable<(string[] Path, JsonObject Section)> Sections(JsonObject section, string[] path)
    {
        yield return (path, section);
        foreach (var (key, value) in section.ToList())
        {
            if (value is JsonObject child)
            {
                foreach (var nested in Sections(child, [.. path, key]))
                {
                    yield return nested;
                }
            }
        }
    }

    private string[] UnreadableCopies() =>
        Directory.GetFiles(_directory.Path, "settings.json" + JsonSettingsStore.UnreadableSuffix + "-*");
}
