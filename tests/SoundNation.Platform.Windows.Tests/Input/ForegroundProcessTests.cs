using System.Diagnostics;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

public sealed class ForegroundProcessTests
{
    [Fact]
    public void ThisProcessIsDescribedByNameAndElevation()
    {
        var info = ForegroundProcess.Describe((uint)Environment.ProcessId);

        using var self = Process.GetCurrentProcess();
        Assert.Equal((uint)Environment.ProcessId, info.ProcessId);
        Assert.Equal(self.ProcessName + ".exe", info.ProcessName, ignoreCase: true);
        Assert.Equal(ForegroundProcess.IsCurrentProcessElevated ? ProcessElevation.Elevated : ProcessElevation.NotElevated, info.Elevation);
        Assert.False(info.BlocksHotkeys);
    }

    [Fact]
    public void AProcessThatDoesNotExistIsUnknown()
    {
        // Process IDs are multiples of 4, so this one never exists.
        var info = ForegroundProcess.Describe(3);

        Assert.Null(info.ProcessName);
        Assert.Equal(ProcessElevation.Unknown, info.Elevation);
        Assert.False(info.BlocksHotkeys);
    }

    [Fact]
    public void OnlyAnElevatedWindowInFrontOfAStandardProcessBlocksHotkeys()
    {
        var elevated = new ForegroundProcessInfo(1, "game.exe", ProcessElevation.Elevated);
        var standard = new ForegroundProcessInfo(1, "game.exe", ProcessElevation.NotElevated);

        Assert.Equal(!ForegroundProcess.IsCurrentProcessElevated, elevated.BlocksHotkeys);
        Assert.False(standard.BlocksHotkeys);
    }
}
