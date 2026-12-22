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
}
