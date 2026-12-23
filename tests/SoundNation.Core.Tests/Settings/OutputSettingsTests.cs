using System.Text.Json;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class OutputSettingsTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "outputs": null, "devices": null }""")]
    [InlineData("""{ "outputs": {} }""")]
    [InlineData("""{ "outputs": { "order": null } }""")]
    [InlineData("""{ "outputs": { "order": [] } }""")]
    public void WhatIsMissingReadsAsNothingSet(string json)
    {
        var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)!;

        Assert.Empty(settings.Outputs.Order);
        Assert.False(settings.Outputs.IsFollowed);
        Assert.Empty(settings.Devices);
    }

    [Fact]
    public void AnEmptyPlaceInTheOrderIsLeftOut()
    {
        var settings = JsonSerializer.Deserialize("""{ "outputs": { "order": [null, { "deviceId": "{A}" }, null] } }""", SettingsJsonContext.Default.AppSettings)!;

        Assert.Equal("{A}", Assert.Single(settings.Outputs.Order).DeviceId);
    }

    [Fact]
    public void TheOrderAndTheNamesAreKept()
    {
        var settings = new AppSettings
        {
            Outputs = new() { Order = [new() { DeviceId = "{A}", Name = "Headphones" }, new() { DeviceId = "{B}", Name = "Speakers" }], Followed = true },
            Devices = new AppSettings().Devices.Add("{a}", new() { Name = "Headset" }),
        };

        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
        var read = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)!;

        Assert.Equal(["{A}", "{B}"], read.Outputs.Order.Select(device => device.DeviceId));
        Assert.True(read.Outputs.IsFollowed);
        Assert.Equal("Headset", read.Devices["{a}"].Name);
    }
}
