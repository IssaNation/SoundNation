using SoundNation.App.Updates;

namespace SoundNation.App.Tests.Updates;

public sealed class UpdateFeedTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAnOverrideUpdatesComeFromGitHubReleases(string? value)
    {
        var feed = UpdateFeed.FromOverride(value);

        Assert.Equal(UpdateFeedKind.GitHubReleases, feed.Kind);
        Assert.Equal("https://github.com/IssaNation/SoundNation", feed.Location);
        Assert.Equal("https://github.com/IssaNation/SoundNation", feed.Description);
    }

    [Fact]
    public void SoundNationItselfAlwaysUsesGitHubAndNeverReadsTheTestFeedVariable()
    {
        var feed = UpdateFeed.ForProduct("SoundNation", name => throw new InvalidOperationException($"{name} was read."));

        Assert.Same(UpdateFeed.GitHub, feed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ATestBuildWithoutATestFeedHasNoUpdates(string? value)
    {
        // It must not read this repository's releases, which hold only SoundNation's own packages.
        Assert.Null(UpdateFeed.ForProduct("SoundNation.UpdateTest", _ => value));
    }

    [Fact]
    public void ATestBuildUsesTheTestFeedTheVariableNames()
    {
        string? readName = null;

        var feed = UpdateFeed.ForProduct("SoundNation.UpdateTest", name =>
        {
            readName = name;
            return @"C:\feeds\test";
        });

        Assert.Equal("SOUNDNATION_UPDATE_FEED", readName);
        Assert.Equal(new UpdateFeed(UpdateFeedKind.Folder, @"C:\feeds\test"), feed);
    }

    [Theory]
    [InlineData("https://example.test/feed/", "https://example.test/feed/")]
    [InlineData("http://localhost:8080/feed", "http://localhost:8080/feed")]
    [InlineData("  https://example.test/a b/  ", "https://example.test/a%20b/")]
    public void AnHttpAddressIsAWebFeed(string value, string expected)
    {
        var feed = UpdateFeed.FromOverride(value);

        Assert.Equal(UpdateFeedKind.Web, feed.Kind);
        Assert.Equal(expected, feed.Location);
        Assert.Equal($"test feed {expected}", feed.Description);
    }

    [Theory]
    [InlineData(@"C:\feeds\test", @"C:\feeds\test")]
    [InlineData(@"  C:\feeds\test  ", @"C:\feeds\test")]
    [InlineData("file:///C:/feeds/test", @"C:\feeds\test")]
    [InlineData(@"\\server\share\feed", @"\\server\share\feed")]
    public void APathIsAFolderFeed(string value, string expected)
    {
        var feed = UpdateFeed.FromOverride(value);

        Assert.Equal(UpdateFeedKind.Folder, feed.Kind);
        Assert.Equal(expected, feed.Location);
        Assert.Equal($"test folder {expected}", feed.Description);
    }

    [Fact]
    public void ARelativePathIsMadeFull()
    {
        var feed = UpdateFeed.FromOverride("feed");

        Assert.Equal(UpdateFeedKind.Folder, feed.Kind);
        Assert.Equal(Path.GetFullPath("feed"), feed.Location);
    }
}
