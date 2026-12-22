using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

public sealed class UpdateSettingsTests
{
    [Fact]
    public void ByDefaultTheUserHasNotBeenAskedAndNothingIsSet()
    {
        var settings = new UpdateSettings();

        Assert.Null(settings.Mode);
        Assert.Null(settings.Channel);
        Assert.Null(settings.LastCheckUtc);
        Assert.Null(settings.HiddenVersion);
    }

    [Theory]
    [InlineData("0.2.0", UpdateChannel.Stable)]
    [InlineData("1.0.0", UpdateChannel.Stable)]
    [InlineData("0.2.0+abc123", UpdateChannel.Stable)]
    [InlineData("0.2.0+build-7", UpdateChannel.Stable)]
    [InlineData("0.2.0-beta.1", UpdateChannel.Beta)]
    [InlineData("0.2.0-rc.2+abc123", UpdateChannel.Beta)]
    public void ChannelOfReadsThePreReleaseSuffix(string version, UpdateChannel expected)
    {
        Assert.Equal(expected, UpdateSettings.ChannelOf(version));
    }

    [Fact]
    public void WithoutAChoiceTheChannelFollowsTheRunningBuild()
    {
        var settings = new UpdateSettings();

        Assert.Equal(UpdateChannel.Stable, settings.EffectiveChannel("0.2.0"));
        Assert.Equal(UpdateChannel.Beta, settings.EffectiveChannel("0.3.0-beta.1"));
    }

    [Fact]
    public void AChosenChannelWins()
    {
        Assert.Equal(UpdateChannel.Beta, new UpdateSettings { Channel = UpdateChannel.Beta }.EffectiveChannel("0.2.0"));
        Assert.Equal(UpdateChannel.Stable, new UpdateSettings { Channel = UpdateChannel.Stable }.EffectiveChannel("0.3.0-beta.1"));
    }
}
