using System.Text.Json.Nodes;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class AppSettingsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void DefaultsUseTheGpuAndQuitWhenTheWindowCloses()
    {
        var settings = new AppSettings();

        Assert.False(settings.LowImpactMode);
        Assert.False(settings.CloseToTray);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheWindowSettingsRoundTripThroughTheStore(bool lowImpactMode, bool closeToTray)
    {
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));

        await store.SaveAsync(new AppSettings { LowImpactMode = lowImpactMode, CloseToTray = closeToTray }, _cancellationToken);
        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(lowImpactMode, loaded.LowImpactMode);
        Assert.Equal(closeToTray, loaded.CloseToTray);
    }

    [Fact]
    public async Task CloseToTrayIsStoredAsACamelCaseKey()
    {
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);

        await store.SaveAsync(new AppSettings { CloseToTray = true }, _cancellationToken);

        var json = JsonNode.Parse(await File.ReadAllTextAsync(path, _cancellationToken))!.AsObject();
        Assert.True((bool)json["closeToTray"]!);
    }

    [Fact]
    public async Task ADocumentWrittenBeforeCloseToTrayExistedReadsAsOff()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 1, "lowImpactMode": true }""", _cancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.True(loaded.LowImpactMode);
        Assert.False(loaded.CloseToTray);
    }
}
