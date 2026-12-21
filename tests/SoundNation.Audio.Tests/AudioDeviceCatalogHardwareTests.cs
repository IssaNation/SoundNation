namespace SoundNation.Audio.Tests;

/// <summary>
/// Tests that need real audio endpoints. CI excludes them with --filter "Category!=Hardware".
/// </summary>
[Trait("Category", "Hardware")]
public sealed class AudioDeviceCatalogHardwareTests
{
    [Fact]
    public void ThisPcHasAtLeastOneActivePlaybackEndpointWithAFormat()
    {
        using var catalog = new AudioDeviceCatalog();

        var endpoints = catalog.Enumerate();

        var render = endpoints.Where(endpoint => endpoint.Direction == AudioDeviceDirection.Render).ToList();
        Assert.NotEmpty(render);
        Assert.All(endpoints, endpoint =>
        {
            Assert.False(string.IsNullOrWhiteSpace(endpoint.Id));
            Assert.False(string.IsNullOrWhiteSpace(endpoint.Name));
            Assert.InRange(endpoint.SampleRate, 8000, 768000);
            Assert.InRange(endpoint.ChannelCount, 1, 32);
        });
    }

    [Fact]
    public void EndpointIdsAreUnique()
    {
        using var catalog = new AudioDeviceCatalog();

        var ids = catalog.Enumerate().Select(endpoint => endpoint.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }
}
