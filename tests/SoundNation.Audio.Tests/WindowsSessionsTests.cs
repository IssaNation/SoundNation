using SoundNation.Audio.Sessions;

namespace SoundNation.Audio.Tests;

/// <summary>The rest needs Windows and a program to change: see <c>mixer try</c> of the Lab.</summary>
public sealed class WindowsSessionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void EveryProgramButTheOwnOneIsAccepted(string? only)
    {
        var accepts = WindowsSessions.CreateFilter(only, @"C:\Programs\SoundNation.exe");
        Assert.True(accepts(1, @"C:\Programs\a.exe"));
        Assert.True(accepts(1, null));
        Assert.False(accepts(1, @"c:\programs\soundnation.exe"));
    }

    [Fact]
    public void ALimitLetsNothingElseThrough()
    {
        var accepts = WindowsSessions.CreateFilter("a.exe; b.exe;", @"C:\Programs\SoundNation.exe");
        Assert.True(accepts(1, @"C:\Programs\A.exe"));
        Assert.True(accepts(1, @"D:\b.exe"));
        Assert.False(accepts(1, @"C:\a.exe\c.exe"));

        // Not known, so perhaps another one.
        Assert.False(accepts(1, null));
    }

    [Fact]
    public void WithoutAJournalThereIsNothingToRecover()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "mixer-journal.json");
        Assert.True(MixerRecovery.Run(path, (_, _) => throw new InvalidOperationException(), TimeSpan.Zero, _ => { }));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }
}
