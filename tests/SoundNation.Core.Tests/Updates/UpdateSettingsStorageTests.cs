using System.Text.Json.Nodes;
using SoundNation.Core.Settings;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

public sealed class UpdateSettingsStorageTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task UpdateSettingsRoundTrip()
    {
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));
        var lastCheck = new DateTimeOffset(2026, 12, 20, 8, 30, 15, TimeSpan.Zero);
        var updates = new UpdateSettings { Mode = UpdateMode.Automatic, Channel = UpdateChannel.Beta, LastCheckUtc = lastCheck };

        await store.SaveAsync(new AppSettings { Updates = updates }, _cancellationToken);
        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(updates, loaded.Updates);
    }

    [Fact]
    public async Task UpdateSettingsAreStoredByNameUnderUpdates()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        var lastCheck = new DateTimeOffset(2026, 12, 20, 8, 30, 15, TimeSpan.Zero);

        await store.SaveAsync(
            new AppSettings { Updates = new() { Mode = UpdateMode.Automatic, Channel = UpdateChannel.Beta, LastCheckUtc = lastCheck } },
            _cancellationToken);

        var updates = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!["updates"]!.AsObject();
        Assert.Equal("Automatic", (string)updates["mode"]!);
        Assert.Equal("Beta", (string)updates["channel"]!);
        Assert.Equal(lastCheck, DateTimeOffset.Parse((string)updates["lastCheckUtc"]!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AHandEditedModeIsReadWhateverTheCase()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "updates": { "mode": "off", "channel": "beta" } }""", _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(UpdateMode.Off, loaded.Updates.Mode);
        Assert.Equal(UpdateChannel.Beta, loaded.Updates.Channel);
    }

    [Fact]
    public async Task AnOlderFileWithoutUpdatesGetsTheDefaults()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 1, "lowImpactMode": true }""", _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.True(loaded.LowImpactMode);
        Assert.Equal(new UpdateSettings(), loaded.Updates);
    }

    [Fact]
    public async Task UpdatesSetToNullByHandGetsTheDefaults()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "updates": null }""", _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.NotNull(loaded.Updates);
        Assert.Equal(UpdateMode.Notify, loaded.Updates.Mode);
    }

    [Theory]
    [InlineData("\"Sometimes\"")]
    [InlineData("\"\"")]
    [InlineData("2")]
    [InlineData("true")]
    [InlineData("{ \"every\": \"week\" }")]
    public async Task AnUnknownModeReadsAsOffAndTheRestOfTheFileIsKept(string mode)
    {
        // Off, not the Notify default: a mode this build cannot read must not turn network checks on.
        var path = _directory.Combine("settings.json");
        var lastCheck = new DateTimeOffset(2026, 12, 20, 8, 30, 15, TimeSpan.Zero);
        await File.WriteAllTextAsync(
            path,
            $$"""{ "closeToTray": true, "updates": { "mode": {{mode}}, "channel": "Beta", "lastCheckUtc": "2026-12-20T08:30:15+00:00" } }""",
            _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(UpdateMode.Off, loaded.Updates.Mode);
        Assert.Equal(UpdateChannel.Beta, loaded.Updates.Channel);
        Assert.Equal(lastCheck, loaded.Updates.LastCheckUtc);
        Assert.True(loaded.CloseToTray);
        Assert.Null(store.UnreadableCopyPath);
        Assert.Equal([path], Directory.GetFiles(_directory.Path));
    }

    [Theory]
    [InlineData("\"Nightly\"")]
    [InlineData("1")]
    [InlineData("false")]
    [InlineData("[\"Beta\"]")]
    public async Task AnUnknownChannelReadsAsTheRunningBuildsOwnChannel(string channel)
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, $$"""{ "updates": { "mode": "Automatic", "channel": {{channel}} } }""", _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Null(loaded.Updates.Channel);
        Assert.Equal(UpdateMode.Automatic, loaded.Updates.Mode);
        Assert.Null(store.UnreadableCopyPath);
    }

    [Fact]
    public async Task ANewerDocumentWithUnknownEnumValuesSurvivesALoadAndASave()
    {
        // As after going back from a beta to a stable build, or to an earlier release.
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """
            {
              "schemaVersion": 7,
              "lowImpactMode": true,
              "closeToTray": true,
              "boards": [{ "name": "Main", "playMode": "Shuffle" }],
              "updates": {
                "mode": "Weekly",
                "channel": "Nightly",
                "lastCheckUtc": "2026-12-20T08:30:15+00:00",
                "skippedVersion": "0.4.0"
              }
            }
            """,
            _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);
        await store.SaveAsync(loaded, _cancellationToken);

        Assert.Null(store.UnreadableCopyPath);
        Assert.Equal(UpdateMode.Off, loaded.Updates.Mode);
        Assert.Null(loaded.Updates.Channel);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!.AsObject();
        Assert.Equal(7, (int)json["schemaVersion"]!);
        Assert.True((bool)json["lowImpactMode"]!);
        Assert.True((bool)json["closeToTray"]!);
        Assert.Equal("Shuffle", (string)json["boards"]![0]!["playMode"]!);
        var updates = json["updates"]!.AsObject();
        Assert.Equal("Off", (string)updates["mode"]!);
        Assert.Null(updates["channel"]);
        Assert.Equal("2026-12-20T08:30:15+00:00", (string)updates["lastCheckUtc"]!);
        Assert.Equal("0.4.0", (string)updates["skippedVersion"]!);
        Assert.Equal([path], Directory.GetFiles(_directory.Path));
    }

    [Theory]
    [InlineData("""{ "updates": { "mode": "Off" }, "closeToTray": yes }""")]
    [InlineData("""{ "updates": { "mode": "Off" }, "lowImpactMode": "true" }""")]
    [InlineData("""{ "updates": { "mode": "Off", "lastCheckUtc": "yesterday" } }""")]
    [InlineData("""{ "updates": { "mode": "Off" """)]
    [InlineData("not json")]
    public async Task AnUnreadableFileTurnsUpdateChecksOffForThisRunAndTheNext(string broken)
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, broken, _cancellationToken);

        using (var store = new JsonSettingsStore(path))
        {
            var loaded = await store.LoadAsync(_cancellationToken);

            Assert.Equal(UpdateMode.Off, loaded.Updates.Mode);
            Assert.Equal(new AppSettings() with { Updates = new() { Mode = UpdateMode.Off } }, loaded);
            Assert.NotNull(store.UnreadableCopyPath);

            // A later load in the same run, as the updater does before each check.
            Assert.Equal(UpdateMode.Off, (await store.LoadAsync(_cancellationToken)).Updates.Mode);
        }

        // The next start.
        using var nextStart = new JsonSettingsStore(path);
        Assert.Equal(UpdateMode.Off, (await nextStart.LoadAsync(_cancellationToken)).Updates.Mode);
        Assert.Null(nextStart.UnreadableCopyPath);
    }

    [Fact]
    public async Task UnknownKeysUnderUpdatesSurviveALoadAndSave()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """{ "updates": { "mode": "Notify", "skippedVersion": "0.4.0", "future": { "x": 1 } } }""",
            _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);
        await store.SaveAsync(loaded with { Updates = loaded.Updates with { Mode = UpdateMode.Automatic } }, _cancellationToken);

        var updates = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!["updates"]!.AsObject();
        Assert.Equal("Automatic", (string)updates["mode"]!);
        Assert.Equal("0.4.0", (string)updates["skippedVersion"]!);
        Assert.Equal(1, (int)updates["future"]!["x"]!);
    }

    [Fact]
    public async Task UpdateAsyncChangesOnlyWhatItIsAskedTo()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(new AppSettings { LowImpactMode = true }, _cancellationToken);
        var lastCheck = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        var returned = await store.UpdateAsync(
            current => current with { Updates = current.Updates with { LastCheckUtc = lastCheck } },
            _cancellationToken);
        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(returned, loaded);
        Assert.True(loaded.LowImpactMode);
        Assert.Equal(lastCheck, loaded.Updates.LastCheckUtc);
    }

    [Fact]
    public async Task ConcurrentUpdatesThroughOneStoreAreNotLost()
    {
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));
        var start = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        await store.SaveAsync(new AppSettings { Updates = new() { LastCheckUtc = start } }, _cancellationToken);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(
            () => store.UpdateAsync(
                current => current with { Updates = current.Updates with { LastCheckUtc = current.Updates.LastCheckUtc!.Value.AddMinutes(1) } },
                _cancellationToken),
            _cancellationToken)));

        var loaded = await store.LoadAsync(_cancellationToken);
        Assert.Equal(start.AddMinutes(20), loaded.Updates.LastCheckUtc);
    }

    [Fact]
    public async Task TheDefaultUpdateAsyncLoadsChangesAndSaves()
    {
        var fake = new InMemorySettingsStore();
        ISettingsStore store = fake;

        var updated = await store.UpdateAsync(current => current with { LowImpactMode = true }, _cancellationToken);

        Assert.True(updated.LowImpactMode);
        Assert.True(fake.Current.LowImpactMode);
        Assert.Equal(1, fake.Saves);
    }
}
