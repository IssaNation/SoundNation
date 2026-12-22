using Avalonia;
using SoundNation.App.Shell;

namespace SoundNation.App.Tests;

/// <summary>
/// Where the small windows at the tray icon and over the game go.
/// </summary>
public sealed class PlacementTests
{
    // A screen at 100 % with the taskbar below, and one left of it at 150 %.
    private static readonly PixelRect Main = new(0, 0, 1920, 1040);
    private static readonly PixelRect Left = new(-2560, -200, 2560, 1400);

    [Theory]
    [InlineData(1000, 1060, 810, 628)]
    [InlineData(1915, 1060, 1528, 628)]
    [InlineData(2, 1060, 12, 628)]
    [InlineData(1000, 700, 810, 300)]
    [InlineData(1000, 5, 810, 12)]
    public void TheFlyoutIsAtThePointerInsideTheWorkingArea(int x, int y, int left, int top) =>
        Assert.Equal(new PixelPoint(left, top), Placement.Near(Main, 1, new(380, 400), new(x, y)));

    [Fact]
    public void TheFlyoutHasTheSizeAndTheDistanceOfItsScreensScaling() =>
        Assert.Equal(new PixelPoint(-18 - 570, 1200 - 18 - 600), Placement.Near(Left, 1.5, new(380, 400), new(-1, 1210)));

    [Fact]
    public void AFlyoutThatIsTooLargeShowsItsBeginning() =>
        Assert.Equal(new PixelPoint(12, 12), Placement.Near(new(0, 0, 300, 200), 1, new(380, 400), new(100, 100)));

    [Fact]
    public void TheFlyoutIsNeverHigherThanTheWorkingArea()
    {
        Assert.Equal(1016, Placement.MaxHeight(Main, 1));
        Assert.Equal((1400 / 1.5) - 24, Placement.MaxHeight(Left, 1.5), 6);
    }

    [Fact]
    public void TheIndicatorIsInTheMiddleNearTheBottom()
    {
        Assert.Equal(new PixelPoint(820, 1040 - 48 - 60), Placement.AtBottom(Main, 1, new(280, 60)));
        Assert.Equal(new PixelPoint(-2560 + 1070, 1200 - 72 - 90), Placement.AtBottom(Left, 1.5, new(280, 60)));
    }
}
