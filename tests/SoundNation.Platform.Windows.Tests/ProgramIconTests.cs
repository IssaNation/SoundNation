using SoundNation.Platform.Windows.Shell;

namespace SoundNation.Platform.Windows.Tests;

public sealed class ProgramIconTests
{
    [Fact]
    public void AProgramHasItsIconInTheSizeThatWasAskedFor()
    {
        var icon = ProgramIcon.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), 48);

        Assert.NotNull(icon);
        Assert.Equal((48, 48), (icon.Width, icon.Height));
        Assert.Equal(48 * 48 * 4, icon.Pixels.Length);

        // Some of it can be seen through, some not, and the colours are not premultiplied.
        var pixels = icon.Pixels.Chunk(4).ToList();
        Assert.Contains(pixels, pixel => pixel[3] == 0);
        Assert.Contains(pixels, pixel => pixel[3] == 255);
        Assert.Contains(pixels, pixel => pixel[..3].Max() > pixel[3]);
    }

    [Fact]
    public void AProgramThatIsGoneHasNone() =>
        Assert.Null(ProgramIcon.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "gone.exe"), 48));

    [Fact]
    public async Task WindowsIsAskedForOneIconAtATime()
    {
        using var item = new WatchedItem();

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Factory.StartNew(
            () => ProgramIcon.GetImage(item, 48, out var _), TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Assert.False(item.HasOverlap);
    }

    private sealed class WatchedItem : IShellItemImageFactory, IDisposable
    {
        private readonly CountdownEvent _both = new(2);

        public bool HasOverlap { get; private set; }

        public int GetImage(ShellNativeMethods.Size size, int flags, out nint bitmap)
        {
            // The first call gives another one the time to come in. If none may, the wait just ends.
            var isFirst = _both.CurrentCount == 2;
            _both.Signal();
            HasOverlap |= isFirst && _both.Wait(TimeSpan.FromMilliseconds(300));
            bitmap = 0;
            return 0;
        }

        public void Dispose() => _both.Dispose();
    }
}
