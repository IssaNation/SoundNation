using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

public class FullScreenWatcherTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1080, true)]
    [InlineData(-8, -8, 1928, 1088, true)]
    [InlineData(0, 0, 1920, 1040, false)]
    [InlineData(1920, 0, 3840, 1080, false)]
    public void AWindowFillsTheScreenOnlyIfItCoversAllOfIt(int left, int top, int right, int bottom, bool expected)
    {
        var screen = new InputNativeMethods.RECT { Right = 1920, Bottom = 1080 };
        Assert.Equal(expected, FullScreenWatcher.Covers(new() { Left = left, Top = top, Right = right, Bottom = bottom }, screen));
    }

    [Fact]
    public void ItCanBeAskedAndTurnedOnAndOff()
    {
        // What is in front on the PC that runs the tests is not known. It is only looked at.
        using var watcher = new FullScreenWatcher();
        _ = watcher.FindProgram();
        watcher.IsWatching = true;
        watcher.IsWatching = true;
        Assert.True(watcher.IsWatching);
        watcher.IsWatching = false;
        Assert.False(watcher.IsWatching);
    }
}
