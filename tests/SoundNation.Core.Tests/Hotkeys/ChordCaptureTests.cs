using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

public sealed class ChordCaptureTests
{
    // "+X" presses X and "-X" lets it go.
    [Theory]
    [InlineData("+F5", "F5")]
    [InlineData("+LeftCtrl +LeftShift +Numpad1", "Ctrl+Shift+Numpad1")]
    [InlineData("+LeftCtrl +Escape", "Ctrl+Escape")]
    [InlineData("+RightCtrl -RightCtrl", "RightCtrl")]
    [InlineData("+LeftAlt +Mouse4", "Alt+Mouse4")]
    [InlineData("+Mouse3", "Mouse3")]
    [InlineData("+LeftCtrl +RightAlt -LeftCtrl", "RightAlt")]
    [InlineData("+RightAlt -RightAlt", "RightAlt")]
    [InlineData("+LeftShift +LeftShift +LeftShift -LeftShift", "LeftShift")]
    public void TheChordIsWhatTheUserPresses(string input, string expected) => Assert.Equal(expected, Capture(input));

    [Theory]
    [InlineData("+Escape -Escape")]
    [InlineData("+LeftCtrl")]
    [InlineData("-LeftCtrl")]
    [InlineData("-F5")]
    [InlineData("+LeftWin -LeftWin")]
    [InlineData("+LeftCtrl +LeftShift -LeftShift -LeftCtrl")]
    [InlineData("+LeftCtrl +Mouse1 -Mouse1 -LeftCtrl")]
    [InlineData("+Mouse2")]
    public void TheseAreNoChord(string input) => Assert.Null(Capture(input));

    private static string? Capture(string input)
    {
        var capture = new ChordCapture();
        foreach (var step in input.Split(' '))
        {
            var isDown = step[0] == '+';
            // A click button is a chord only with a modifier, which does not matter here.
            var trigger = Chord.Parse(step[1..] is "Mouse1" or "Mouse2" ? "Ctrl+" + step[1..] : step[1..]);
            var inputEvent = trigger.IsMouse
                ? InputEvent.ForMouseButton(trigger.MouseButton, isDown, timestamp: 0)
                : InputEvent.ForKey(trigger.Key, isDown, timestamp: 0);
            if (capture.TryComplete(inputEvent, out var chord))
            {
                return chord.ToString();
            }
        }

        return null;
    }
}
