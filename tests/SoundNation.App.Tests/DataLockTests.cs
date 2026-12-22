using SoundNation.App.Startup;

namespace SoundNation.App.Tests;

public sealed class DataLockTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void OnlyOneCopyHasTheSettingsAtATime()
    {
        var folder = _directory.Combine("Roaming");

        using (var first = DataLock.TryTake(folder))
        {
            Assert.NotNull(first);
            Assert.Null(DataLock.TryTake(folder));
        }

        using var next = DataLock.TryTake(folder);
        Assert.NotNull(next);
    }

    [Fact]
    public void AFolderThatCannotBeWrittenDoesNotKeepTheAppFromStarting()
    {
        // A file where the folder should be.
        var folder = _directory.Combine("Roaming");
        File.WriteAllText(folder, "x");

        using var taken = DataLock.TryTake(folder);

        Assert.NotNull(taken);
    }
}
