using SoundNation.Core.Diagnostics;

namespace SoundNation.Core.Tests.Diagnostics;

/// <summary>
/// Reading the log back. Writing it is covered by the tests of the updater's log.
/// </summary>
public sealed class LogFileTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void TheLastLinesComeFromBothFilesWhenTheNewOneIsShort()
    {
        var file = new LogFile(_directory.Combine("app.log"));
        Assert.Empty(file.ReadLastLines(3));
        File.WriteAllText(file.FilePath + ".old", "1\r\n2\r\n3\r\n");
        file.Append("4\r\n5\r\n");

        Assert.Equal(["3", "4", "5"], file.ReadLastLines(3));
        Assert.Equal(["5"], file.ReadLastLines(1));
        Assert.Equal(["1", "2", "3", "4", "5"], file.ReadLastLines(100));
    }

    [Fact]
    public void AFileThatCannotBeReadIsLeftOut()
    {
        var file = new LogFile(_directory.Combine("app.log"));
        file.Append("1\r\n");

        using (new FileStream(file.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(file.ReadLastLines(3));
        }

        Assert.Equal(["1"], file.ReadLastLines(3));
    }
}
