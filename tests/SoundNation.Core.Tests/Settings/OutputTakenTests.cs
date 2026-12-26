using System.Text.Json;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

/// <summary>
/// The way back to the output from before SoundNation switched.
/// </summary>
public sealed class OutputTakenTests
{
    private static readonly AudioDeviceChoice A = new() { DeviceId = "{A}", Name = "Headphones" };
    private static readonly AudioDeviceChoice B = new() { DeviceId = "{B}", Name = "Speakers" };

    [Fact]
    public void TheFirstDeviceStaysTheOneToGoBackTo()
    {
        var taken = OutputTaken.After(null, A, "{B}");
        Assert.Equal((A, "{B}"), (taken!.Before, taken.To));

        // Windows does not always write an ID in the same case.
        taken = OutputTaken.After(taken, B with { DeviceId = "{b}" }, "{C}");
        Assert.Equal((A, "{C}"), (taken!.Before, taken.To));
        Assert.Equal(A, taken.GetBefore("{c}"));
    }

    [Fact]
    public void BackAtTheFirstDeviceThereIsNothingToGoBackTo() =>
        Assert.Null(OutputTaken.After(OutputTaken.After(null, A, "{B}"), B, "{a}"));

    [Fact]
    public void WhatSomebodyChoseInWindowsSinceIsTheNewStart()
    {
        var taken = OutputTaken.After(null, A, "{B}")!;

        Assert.Null(taken.GetBefore("{C}"));
        Assert.Equal("{C}", OutputTaken.After(taken, new() { DeviceId = "{C}" }, "{A}")!.Before!.DeviceId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WithoutADeviceBeforeThereIsNoWayBack(string? id)
    {
        Assert.Null(OutputTaken.After(null, id is null ? null : new() { DeviceId = id }, "{B}"));
        Assert.Null(new OutputTaken { Before = A, To = "{B}" }.GetBefore(id));
        Assert.Null(new OutputTaken { Before = id is null ? null : new() { DeviceId = id }, To = "{B}" }.GetBefore("{B}"));
    }

    [Fact]
    public void ItIsKeptInTheSettings()
    {
        var settings = new AppSettings
        {
            Outputs = new() { Taken = OutputTaken.After(null, A, "{B}") },
            Audio = new() { MeFollowsOutput = true },
        };

        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
        var read = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)!;

        Assert.Equal(A, read.Outputs.Taken!.GetBefore("{B}"));
        Assert.True(read.Audio.MeFollowsOutput);
    }
}
