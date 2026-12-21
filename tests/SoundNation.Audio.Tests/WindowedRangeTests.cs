using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Tests;

public sealed class WindowedRangeTests
{
    [Fact]
    public void ItIsUnknownUntilTheFirstValue()
    {
        var range = new WindowedRange();

        Assert.True(double.IsNaN(range.Min));
        Assert.True(double.IsNaN(range.Max));
    }

    [Fact]
    public void ItTracksTheLowestAndHighestValue()
    {
        var range = new WindowedRange();

        foreach (var value in new[] { 5.0, 2.0, 9.0, 4.0 })
        {
            range.Add(value);
        }

        Assert.Equal(2.0, range.Min);
        Assert.Equal(9.0, range.Max);
    }

    [Fact]
    public void AResetStartsANewWindowAtTheNextValue()
    {
        var range = new WindowedRange();
        range.Add(1);
        range.Add(10);

        range.RequestReset();
        Assert.Equal(1, range.Min);

        range.Add(5);
        range.Add(6);
        Assert.Equal(5, range.Min);
        Assert.Equal(6, range.Max);
    }
}
