namespace SoundNation.Core.Tests;

public sealed class AppInfoTests
{
    [Fact]
    public void FromAssemblyReadsTheProductNameAndVersionStampedByTheBuild()
    {
        var info = AppInfo.FromAssembly(typeof(AppInfo).Assembly);

        Assert.Equal("SoundNation", info.ProductName);
        Assert.Equal("0.0.1", info.Version);
    }

    [Fact]
    public void DisplayVersionShowsAShortRevisionWhenKnown()
    {
        var info = new AppInfo("SoundNation", "1.2.3", "4dd23afc0ffee");

        Assert.Equal("1.2.3 (4dd23af)", info.DisplayVersion);
        Assert.Equal("SoundNation 1.2.3 (4dd23af)", info.ToString());
    }

    [Fact]
    public void DisplayVersionIsTheVersionAloneWithoutARevision()
    {
        var info = new AppInfo("SoundNation", "1.2.3", sourceRevision: " ");

        Assert.Null(info.SourceRevision);
        Assert.Equal("1.2.3", info.DisplayVersion);
    }
}
