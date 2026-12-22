using SoundNation.Core.Outputs;
using static SoundNation.Core.Tests.Outputs.OutputSwitchTests;

namespace SoundNation.Core.Tests.Outputs;

/// <summary>
/// The order is always a, b, c. Other letters are devices that are not in it.
/// </summary>
public sealed class OutputFollowerTests
{
    private const string Order = "abc";

    [Theory]

    // The device in use goes. Windows has moved on already, or not yet.
    [InlineData("abc", "a", "bc", "b", "a>b")]
    [InlineData("abc", "a", "bc", "c", "a>b")]
    [InlineData("abx", "a", "bx", "x", "a>b")]
    [InlineData("abx", "a", "bx", null, "a>b")]
    [InlineData("abc", "b", "ac", "c", "b>a")]
    [InlineData("ax", "a", "x", "x", null)]
    [InlineData("a", "a", "", null, null)]

    // Another one goes.
    [InlineData("abc", "a", "ab", "a", null)]
    [InlineData("abc", "b", "bc", "b", null)]
    [InlineData("abx", "a", "ab", "a", null)]

    // One that is not in the order goes while it is in use.
    [InlineData("abx", "x", "ab", "b", null)]

    // One comes.
    [InlineData("bc", "b", "abc", "b", "b>a")]
    [InlineData("c", "c", "abc", "c", "c>a")]
    [InlineData("ac", "a", "abc", "a", null)]
    [InlineData("b", "b", "bx", "b", null)]
    [InlineData("bx", "x", "abx", "x", null)]
    [InlineData("x", null, "ax", null, null)]

    // One comes, and Windows goes there by itself.
    [InlineData("bc", "b", "abc", "a", "b>a")]
    [InlineData("ac", "a", "abc", "b", null)]
    [InlineData("b", "b", "bx", "x", null)]
    [InlineData("bx", "x", "abx", "a", null)]

    // One goes and another one comes at the same time.
    [InlineData("bc", "b", "ac", "c", "b>a")]
    [InlineData("ac", "a", "bc", "c", "a>b")]

    // Only the default changes.
    [InlineData("abc", "a", "abc", "b", null)]
    [InlineData("abc", "b", "abc", "x", null)]
    [InlineData("abc", "a", "abc", null, null)]

    // Only the case of the letters does.
    [InlineData("abc", "a", "ABC", "A", null)]
    public void OneEvent(string before, string? used, string after, string? now, string? expected)
    {
        var follower = new OutputFollower();

        Assert.Null(follower.Look(Ids(Order), Ids(before), used));
        Assert.Equal(expected, Show(follower.Look(Ids(Order), Ids(after), now)));
    }

    [Fact]
    public void TheFirstLookOnlyRemembers() => Assert.Null(new OutputFollower().Look(Ids(Order), Ids("abc"), "c"));

    [Fact]
    public void WithoutAnOrderNothingHappens()
    {
        var follower = new OutputFollower();
        follower.Look([], Ids("ab"), "a");

        Assert.Null(follower.Look([], Ids("b"), "b"));
        Assert.Null(follower.Look([], Ids("ab"), "b"));
    }

    [Fact]
    public void AHeadsetThatGoesAndComesBackIsUsedAgain()
    {
        var follower = Start("ab", "a");

        Assert.Equal("a>b", Show(follower.Look(Ids(Order), Ids("b"), "b")));
        follower.OnSwitched("b");
        Assert.Null(follower.Look(Ids(Order), Ids("b"), "b"));
        Assert.Equal("b>a", Show(follower.Look(Ids(Order), Ids("ab"), "b")));
    }

    [Fact]
    public void ADefaultThatWindowsChoseAfterALossIsLeftAgain()
    {
        var follower = Start("ax", "a");

        Assert.Null(follower.Look(Ids(Order), Ids("x"), "x"));
        Assert.Null(follower.Look(Ids(Order), Ids("x"), "x"));
        Assert.Equal("x>c", Show(follower.Look(Ids(Order), Ids("cx"), "x")));
    }

    [Fact]
    public void ADefaultThatWindowsChoseCanGoToo()
    {
        var follower = Start("axy", "a");

        Assert.Null(follower.Look(Ids(Order), Ids("xy"), "x"));
        Assert.Null(follower.Look(Ids(Order), Ids("y"), "y"));
        Assert.Equal("y>b", Show(follower.Look(Ids(Order), Ids("by"), "y")));
    }

    [Fact]
    public void AfterNothingWasLeftTheNextOneOfTheOrderIsTaken()
    {
        var follower = Start("a", "a");

        Assert.Null(follower.Look(Ids(Order), [], null));
        Assert.Equal(">b", Show(follower.Look(Ids(Order), Ids("bx"), "x")));
    }

    [Fact]
    public void AChoiceAfterALossIsNoLongerForced()
    {
        var follower = Start("axy", "a");

        Assert.Null(follower.Look(Ids(Order), Ids("xy"), "x"));
        Assert.Null(follower.Look(Ids(Order), Ids("xy"), "y"));
        Assert.Null(follower.Look(Ids(Order), Ids("axy"), "y"));
        Assert.Null(follower.Look(Ids(Order), Ids("axy"), "x"));
        Assert.Null(follower.Look(Ids(Order), Ids("xy"), "x"));
        Assert.Null(follower.Look(Ids(Order), Ids("axy"), "x"));
    }

    [Fact]
    public void ASwitchByHandHoldsUntilTheNextEvent()
    {
        var follower = Start("bc", "b");

        follower.OnSwitched("c");
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), "c"));
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), "c"));
        Assert.Equal("c>a", Show(follower.Look(Ids(Order), Ids("abc"), "c")));
    }

    [Fact]
    public void ASwitchByHandToALowerOneSurvivesALossOfTheHigherOne()
    {
        var follower = Start("abc", "a");

        follower.OnSwitched("c");
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), "c"));
        Assert.Equal("c>a", Show(follower.Look(Ids(Order), Ids("abc"), "c")));
    }

    [Fact]
    public void ADeviceOutsideTheOrderThatTheUserChoseIsLeftAlone()
    {
        var follower = Start("abx", "a");

        follower.OnSwitched("x");
        Assert.Null(follower.Look(Ids(Order), Ids("bx"), "x"));
        Assert.Null(follower.Look(Ids(Order), Ids("abx"), "x"));
    }

    [Fact]
    public void ItIsNotTriedAgainWhenAnotherProgramSwitchesBack()
    {
        var follower = Start("bc", "b");

        Assert.Equal("b>a", Show(follower.Look(Ids(Order), Ids("abc"), "b")));
        follower.OnSwitched("a");
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), "b"));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), "a"));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), "b"));
    }

    [Fact]
    public void ItIsNotTriedAgainWhenWindowsRefuses()
    {
        var follower = Start("bc", "b");

        Assert.Equal("b>a", Show(follower.Look(Ids(Order), Ids("abc"), "b")));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), "b"));
        Assert.Null(follower.Look(Ids(Order), Ids("abcx"), "b"));
    }

    [Fact]
    public void AChangeOfTheOrderIsNoEvent()
    {
        var follower = Start("abc", "a");

        Assert.Null(follower.Look(Ids("cba"), Ids("abc"), "a"));
        Assert.Equal("a>c", Show(follower.Look(Ids("cba"), Ids("bc"), "b")));
    }

    private static OutputFollower Start(string connected, string used)
    {
        var follower = new OutputFollower();
        follower.Look(Ids(Order), Ids(connected), used);
        return follower;
    }

    private static string? Show(OutputStep? step) => step is null ? null : $"{step.Left}>{step.Target}";
}
