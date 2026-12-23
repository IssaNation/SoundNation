using SoundNation.Core.Outputs;
using static SoundNation.Core.Tests.Outputs.OutputSwitchTests;

namespace SoundNation.Core.Tests.Outputs;

/// <summary>
/// Each step is the connected devices, the main one and the one for calls: "abx a x". "-" is none.
/// </summary>
public sealed class OutputWatchTests
{
    [Theory]
    [InlineData("abx a a", "abx x x", true)]
    [InlineData("abx a a", "abx x a", true)]

    // Only the calls, or only the case of the letters.
    [InlineData("abx a a", "abx a x", false)]
    [InlineData("abx a a", "ABX A A", false)]

    // Windows moves on after a loss, at once or in a second step.
    [InlineData("abx a a", "bx b b", false)]
    [InlineData("bx - -", "bx b b", false)]
    [InlineData("bx a a", "bx b b", false)]

    // Or goes to a device that comes.
    [InlineData("bx b b", "abx a a", false)]
    public void AChoiceIsAChangeWhileTheDevicesStay(string before, string after, bool expected)
    {
        var watch = new OutputWatch();

        Assert.False(See(watch, before));
        Assert.Equal(expected, See(watch, after));
        Assert.False(See(watch, after));
    }

    [Theory]

    // The one for calls goes, and Windows uses another one for them, at once or in a second step.
    [InlineData(true, "abx a x", "ab a a")]
    [InlineData(true, "abx a x", "ab a b", "a a a")]

    // Other devices come and go meanwhile, and the main one changes.
    [InlineData(true, "abx a x", "ab a a", "abc a a", "bc b b", "bc c b")]

    // Windows has none for calls at first.
    [InlineData(true, "abx a x", "abx a -", "ab a a")]
    [InlineData(true, "abx a x", "ab a -", "ab a a")]
    [InlineData(false, "abx a x", "abx a -", "abx a a", "ab a a")]

    // Both go.
    [InlineData(true, "abx a x", "b b b")]

    // It is back.
    [InlineData(false, "abx a x", "ab a a", "abx a x")]
    [InlineData(false, "abx a x", "ab a a", "abX a a")]

    // Somebody chose another one for calls.
    [InlineData(false, "abx a x", "ab a a", "ab a b")]

    // That one goes too.
    [InlineData(true, "abxy a x", "aby a a", "aby a y", "ab a a")]

    // Calls had no device of their own, or it was not that one that went.
    [InlineData(false, "abx a a", "bx b b")]
    [InlineData(false, "abx a x", "bx b x")]
    [InlineData(false, "abx a X", "ax a x")]
    public void ADeviceForCallsIsAwayUntilItIsBackOrChanged(bool expected, params string[] steps)
    {
        var watch = new OutputWatch();
        foreach (var step in steps)
        {
            See(watch, step);
        }

        Assert.Equal(expected, watch.AreCallsAway);
    }

    // Unlike for the main one, it counts that calls alone have another device now.
    [Theory]
    [InlineData(true, "abx a a", "abx a x")]
    [InlineData(true, "abx a a", "abx x x")]
    [InlineData(false, "abx a a", "abx a a")]
    [InlineData(false, "abx a a", "abx x a")]
    [InlineData(false, "abx a x", "ab a a")]
    [InlineData(false, "ab a a", "abx a x")]
    [InlineData(false, "abx a x", "abx a -")]
    [InlineData(false, "abx a a", "abx a x", "abx a x")]
    public void AnotherDeviceForCallsIsAChoiceWhileTheDevicesStay(bool expected, params string[] steps)
    {
        var watch = new OutputWatch();
        foreach (var step in steps)
        {
            See(watch, step);
        }

        Assert.Equal(expected, watch.AreCallsChosen);
    }

    private static bool See(OutputWatch watch, string step)
    {
        var parts = step.Split(' ');
        return watch.See(Ids(parts[0]), new(Id(parts[1]), Id(parts[2])));
    }

    private static string? Id(string letter) => letter == "-" ? null : letter;
}
