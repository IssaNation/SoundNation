using SoundNation.Core.Outputs;

namespace SoundNation.Core.Tests.Outputs;

public sealed class OutputSwitchTests
{
    [Theory]
    [InlineData("a", "a", "a", true, true, true)]
    [InlineData("a", "a", "x", true, true, false)]
    [InlineData("a", "a", null, true, true, false)]
    [InlineData("a", "x", "a", true, false, true)]
    [InlineData("a", "x", "x", true, false, false)]
    [InlineData("a", null, "a", true, false, true)]
    [InlineData("a", "b", "a", true, false, true)]
    [InlineData("a", "a", "b", true, true, false)]
    [InlineData("A", "a", "A", true, true, true)]
    [InlineData(null, null, null, true, true, false)]
    [InlineData(null, null, "x", true, true, false)]
    [InlineData("b", "b", "x", false, false, false)]
    [InlineData("b", "x", "b", false, false, false)]
    [InlineData("B", "a", "x", false, false, false)]
    public void CallsAndHearingMoveOnlyFromTheDeviceThatIsLeft(string? main, string? communications, string? hearing, bool movesMain, bool movesCommunications, bool movesHearing)
    {
        var plan = OutputSwitch.Plan("b", new(main, communications), hearing);

        Assert.Equal(new("b", movesMain, movesCommunications, movesHearing), plan);
    }

    [Theory]
    [InlineData("s", "s", "a", true, true, true)]
    [InlineData("b", "b", "a", false, false, true)]
    [InlineData("s", "x", "s", true, false, true)]
    [InlineData("b", "b", "x", false, false, false)]
    public void HearingAlsoMovesWhenWindowsLeftTheDeviceByItself(string main, string communications, string hearing, bool movesMain, bool movesCommunications, bool movesHearing)
    {
        var plan = OutputSwitch.Plan("b", new(main, communications), hearing, left: new("a", "a"));

        Assert.Equal(new("b", movesMain, movesCommunications, movesHearing), plan);
    }

    [Theory]

    // They were on the device that went or that is left.
    [InlineData("a", "a", "x", "x", true)]
    [InlineData("a", "a", "x", "a", true)]
    [InlineData("a", "a", "b", "a", true)]

    // They had a device of their own. Windows may have put them together for now, if that one went too.
    [InlineData("a", "x", "x", "x", false)]
    [InlineData("a", "y", "x", "x", false)]
    [InlineData("a", "x", "b", "x", false)]

    // Windows has given them back a device of their own.
    [InlineData("a", "a", "a", "y", false)]
    [InlineData("a", "a", "b", "y", false)]
    public void CallsMoveWithADeviceThatCameOrWentOnlyIfTheyWereTogether(string leftMain, string leftCommunications, string main, string communications, bool movesCommunications) =>
        Assert.Equal(movesCommunications, OutputSwitch.Plan("b", new(main, communications), hearing: null, new(leftMain, leftCommunications)).ChangesCommunications);

    [Fact]
    public void CallsStayWhileTheirOwnDeviceIsAway() =>
        Assert.Equal(new("b", true, false, true), OutputSwitch.Plan("b", new("a", "a"), hearing: "a", areCallsAway: true));

    [Theory]
    [InlineData("b", "b", "b", true, true, true)]
    [InlineData("b", "a", "b", true, true, false)]
    [InlineData("a", "b", "b", true, true, false)]
    [InlineData("b", "b", "a", true, true, false)]
    [InlineData("b", "b", "a", true, false, true)]
    [InlineData("a", "a", "B", false, true, true)]
    public void ASwitchIsDoneWhenAllThatHadToMoveDid(string main, string console, string communications, bool movesMain, bool movesCommunications, bool expected) =>
        Assert.Equal(expected, new OutputSwitch("b", movesMain, movesCommunications, false).IsDone(new(main, communications) { Console = console }));

    [Theory]
    [InlineData("abc", "abc", "a", "b")]
    [InlineData("abc", "abc", "c", "a")]
    [InlineData("abc", "ac", "a", "c")]
    [InlineData("abc", "ab", "b", "a")]
    [InlineData("abc", "ABC", "A", "b")]
    [InlineData("abc", "bcx", "x", "b")]
    [InlineData("abc", "bc", null, "b")]
    [InlineData("abc", "ax", "a", null)]
    [InlineData("abc", "x", "x", null)]
    [InlineData("abc", "", null, null)]
    [InlineData("a", "a", "a", null)]
    [InlineData("a", "ax", "x", "a")]
    [InlineData("", "abc", "a", null)]
    public void TheHotkeyGoesToTheNextConnectedOne(string order, string connected, string? current, string? expected) =>
        Assert.Equal(expected, OutputSwitch.FindNext(Ids(order), Ids(connected), current));

    internal static string[] Ids(string letters) => [.. letters.Select(letter => letter.ToString())];
}
