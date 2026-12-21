using System.Text.Json.Nodes;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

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
    public async Task ADocumentWithoutASchemaVersionIsReadAsTheCurrentVersion()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "lowImpactMode": true }""", _cancellationToken);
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

    [Fact]
    public async Task AnUnreadableDocumentIsKeptAsideAndDefaultsAreReturned()
    {
        var path = _directory.Combine("settings.json");
        const string Broken = "{ \"lowImpactMode\": tru";
        await File.WriteAllTextAsync(path, Broken, _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(new AppSettings(), loaded);
        Assert.False(File.Exists(path));
        Assert.Equal(Broken, await File.ReadAllTextAsync(path + JsonSettingsStore.UnreadableSuffix, _cancellationToken));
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
}
