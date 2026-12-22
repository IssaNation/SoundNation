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

        Assert.Null(follower.Look(Ids(Order), Ids(before), On(used)));
        Assert.Equal(expected, Show(follower.Look(Ids(Order), Ids(after), On(now))));
    }

    [Fact]
    public void TheFirstLookOnlyRemembers() => Assert.Null(new OutputFollower().Look(Ids(Order), Ids("abc"), On("c")));

    [Fact]
    public void WithoutAnOrderNothingHappens()
    {
        var follower = new OutputFollower();
        follower.Look([], Ids("ab"), On("a"));

        Assert.Null(follower.Look([], Ids("b"), On("b")));
        Assert.Null(follower.Look([], Ids("ab"), On("b")));
    }

    [Fact]
    public void AHeadsetThatGoesAndComesBackIsUsedAgain()
    {
        var follower = Start("ab", "a");

        Assert.Equal("a>b", Show(follower.Look(Ids(Order), Ids("b"), On("b"))));
        follower.OnSwitched(On("b"));
        Assert.Null(follower.Look(Ids(Order), Ids("b"), On("b")));
        Assert.Equal("b>a", Show(follower.Look(Ids(Order), Ids("ab"), On("b"))));
    }

    [Fact]
    public void ADefaultThatWindowsChoseAfterALossIsLeftAgain()
    {
        var follower = Start("ax", "a");

        Assert.Null(follower.Look(Ids(Order), Ids("x"), On("x")));
        Assert.Null(follower.Look(Ids(Order), Ids("x"), On("x")));
        Assert.Equal("x>c", Show(follower.Look(Ids(Order), Ids("cx"), On("x"))));
    }

    [Fact]
    public void ADefaultThatWindowsChoseCanGoToo()
    {
        var follower = Start("axy", "a");

        Assert.Null(follower.Look(Ids(Order), Ids("xy"), On("x")));
        Assert.Null(follower.Look(Ids(Order), Ids("y"), On("y")));
        Assert.Equal("y>b", Show(follower.Look(Ids(Order), Ids("by"), On("y"))));
    }

    [Fact]
    public void AfterNothingWasLeftTheNextOneOfTheOrderIsTaken()
    {
        var follower = Start("a", "a");

        Assert.Null(follower.Look(Ids(Order), [], On(null)));
        Assert.Equal(">b", Show(follower.Look(Ids(Order), Ids("bx"), On("x"))));
    }

    [Fact]
    public void AChoiceAfterALossIsNoLongerForced()
    {
        var follower = Start("axy", "a");

        Assert.Null(follower.Look(Ids(Order), Ids("xy"), On("x")));
        Assert.Null(follower.Look(Ids(Order), Ids("xy"), On("y")));
        Assert.Null(follower.Look(Ids(Order), Ids("axy"), On("y")));
        Assert.Null(follower.Look(Ids(Order), Ids("axy"), On("x")));
        Assert.Null(follower.Look(Ids(Order), Ids("xy"), On("x")));
        Assert.Null(follower.Look(Ids(Order), Ids("axy"), On("x")));
    }

    [Fact]
    public void ASwitchByHandHoldsUntilTheNextEvent()
    {
        var follower = Start("bc", "b");

        follower.OnSwitched(On("c"));
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), On("c")));
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), On("c")));
        Assert.Equal("c>a", Show(follower.Look(Ids(Order), Ids("abc"), On("c"))));
    }

    [Fact]
    public void ASwitchByHandToALowerOneSurvivesALossOfTheHigherOne()
    {
        var follower = Start("abc", "a");

        follower.OnSwitched(On("c"));
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), On("c")));
        Assert.Equal("c>a", Show(follower.Look(Ids(Order), Ids("abc"), On("c"))));
    }

    [Fact]
    public void ADeviceOutsideTheOrderThatTheUserChoseIsLeftAlone()
    {
        var follower = Start("abx", "a");

        follower.OnSwitched(On("x"));
        Assert.Null(follower.Look(Ids(Order), Ids("bx"), On("x")));
        Assert.Null(follower.Look(Ids(Order), Ids("abx"), On("x")));
    }

    [Fact]
    public void ItIsNotTriedAgainWhenAnotherProgramSwitchesBack()
    {
        var follower = Start("bc", "b");

        Assert.Equal("b>a", Show(follower.Look(Ids(Order), Ids("abc"), On("b"))));
        follower.OnSwitched(On("a"));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), On("b")));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), On("a")));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), On("b")));
    }

    [Fact]
    public void ItIsNotTriedAgainWhenWindowsRefuses()
    {
        var follower = Start("bc", "b");

        Assert.Equal("b>a", Show(follower.Look(Ids(Order), Ids("abc"), On("b"))));
        Assert.Null(follower.Look(Ids(Order), Ids("abc"), On("b")));
        Assert.Null(follower.Look(Ids(Order), Ids("abcx"), On("b")));
    }

    [Fact]
    public void AChangeOfTheOrderIsNoEvent()
    {
        var follower = Start("abc", "a");

        Assert.Null(follower.Look(Ids("cba"), Ids("abc"), On("a")));
        Assert.Equal("a>c", Show(follower.Look(Ids("cba"), Ids("bc"), On("b"))));
    }

    // What is connected and used, then what is connected and what somebody chose.
    [Theory]

    // The device in use goes, and Windows moves on by itself.
    [InlineData("abcx", "a", "bcx", "x", null)]
    [InlineData("abcx", "a", "bcx", "c", null)]

    // The order wants the same, and "You hear" is still where it was.
    [InlineData("abcx", "a", "bcx", "b", "a>b")]

    // One comes. Whether Windows went there or somebody chose it cannot be told, and it makes no difference.
    [InlineData("bc", "b", "abc", "a", "b>a")]
    [InlineData("bc", "b", "abc", "c", null)]

    // The choice comes first, and then nothing else does.
    [InlineData("abx", "a", "abx", "x", null)]
    public void AChoiceInWindowsBeforeTheNextLook(string before, string used, string after, string chosen, string? expected)
    {
        var follower = Start(before, used);

        follower.OnChosen(On(chosen), Ids(after));
        Assert.Equal(expected, Show(follower.Look(Ids(Order), Ids(after), On(chosen))));

        // It counts once.
        Assert.Null(follower.Look(Ids(Order), Ids(after), On(chosen)));
    }

    [Fact]
    public void AChoiceThatWindowsHadToLeaveAgainIsNone()
    {
        var follower = Start("abcx", "a");

        follower.OnChosen(On("x"), Ids("bcx"));

        Assert.Equal("a>b", Show(follower.Look(Ids(Order), Ids("bc"), On("c"))));
    }

    [Fact]
    public void WhatComesAfterAChoiceCounts()
    {
        var follower = Start("bcx", "b");

        follower.OnChosen(On("c"), Ids("bcx"));

        Assert.Equal("c>a", Show(follower.Look(Ids(Order), Ids("abcx"), On("c"))));
    }

    [Fact]
    public void ADeviceThatWasLeftBeforeItWentIsNoLoss()
    {
        var follower = Start("abx", "a");

        follower.OnChosen(On("x"), Ids("abx"));

        Assert.Null(follower.Look(Ids(Order), Ids("bx"), On("x")));
    }

    [Fact]
    public void AWishByHandCountsMoreThanWhatCameBeforeItAndLessThanWhatCameAfter()
    {
        var follower = Start("c", "c");

        // b came before the wish, and a after it.
        follower.OnSwitched(On("c"), Ids("bc"));
        Assert.Null(follower.Look(Ids(Order), Ids("bc"), On("c")));

        follower.OnSwitched(On("c"), Ids("bc"));
        Assert.Equal("c>a", Show(follower.Look(Ids(Order), Ids("abc"), On("c"))));
    }

    [Fact]
    public void WhatWindowsPlayedCallsToBeforeIsPassedOn()
    {
        var follower = new OutputFollower();
        follower.Look(Ids(Order), Ids("abx"), new("a", "x"));

        Assert.Equal(new("b", new("a", "x")), follower.Look(Ids(Order), Ids("bx"), On("x")));
        follower.OnSwitched(new("b", "x"));
        Assert.Equal(new("a", new("b", "x")), follower.Look(Ids(Order), Ids("abx"), new("b", "x")));
    }

    private static OutputFollower Start(string connected, string used)
    {
        var follower = new OutputFollower();
        follower.Look(Ids(Order), Ids(connected), On(used));
        return follower;
    }

    private static string? Show(OutputStep? step) => step is null ? null : $"{step.Left.Main}>{step.Target}";

    private static OutputDefaults On(string? main) => new(main, main);
}
