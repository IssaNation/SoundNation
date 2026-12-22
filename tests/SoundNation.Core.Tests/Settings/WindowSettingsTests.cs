using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class WindowSettingsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("""{ "schemaVersion": 1 }""")]
    [InlineData("""{ "window": null, "setup": null }""")]
    [InlineData("""{ "window": { "width": 1e999, "height": -5, "tileSize": 1e999 }, "setup": {} }""")]
    [InlineData("""{ "window": { "width": 0, "height": 1e9 } }""")]
    public async Task WhatIsMissingOrImpossibleMeansNotSet(string json)
    {
        var settings = await LoadAsync(json);

        Assert.Equal(new WindowSettings(), settings.Window);
        Assert.Equal(WindowSettings.DefaultTileSize, settings.Window.EffectiveTileSize);
        Assert.False(settings.Setup.Completed);
    }

    [Theory]
    [InlineData(1, WindowSettings.MinTileSize)]
    [InlineData(200, 200)]
    [InlineData(9999, WindowSettings.MaxTileSize)]
    public void TheTileSizeIsBroughtIntoRange(double saved, double expected) =>
        Assert.Equal(expected, new WindowSettings { TileSize = saved }.EffectiveTileSize);

    [Fact]
    public async Task EverythingRoundTripsWithUnknownKeys()
    {
        var settings = await LoadAsync(
            """
            {
              "window": { "width": 1280, "height": 800, "maximized": true, "lastBoard": "favorites", "tileSize": 200, "opensOnMixer": true, "x": 1 },
              "setup": { "completed": true, "y": 2 }
            }
            """);
        var path = _directory.Combine("again.json");
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(settings, _cancellationToken);
        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal((1280, 800, true, 200), (loaded.Window.Width, loaded.Window.Height, loaded.Window.Maximized, loaded.Window.TileSize));
        Assert.True(loaded.Window.OpensOnMixer);
        Assert.Equal(WindowSettings.Favorites, loaded.Window.LastBoard);
        Assert.True(loaded.Setup.Completed);
        Assert.Equal((1, 2), (loaded.Window.UnknownKeys!["x"].GetInt32(), loaded.Setup.UnknownKeys!["y"].GetInt32()));
    }

    private async Task<AppSettings> LoadAsync(string json)
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, json, _cancellationToken);
        using var store = new JsonSettingsStore(path);
        return await store.LoadAsync(_cancellationToken);
    }
}
