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
            // 0 is documented as "Windows did not report one" (AudioDeviceInfo).
            Assert.True(endpoint.SampleRate is 0 or (>= 8000 and <= 768000), $"{endpoint.Name}: sample rate {endpoint.SampleRate}");
            Assert.True(endpoint.ChannelCount is 0 or (>= 1 and <= 32), $"{endpoint.Name}: channel count {endpoint.ChannelCount}");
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
