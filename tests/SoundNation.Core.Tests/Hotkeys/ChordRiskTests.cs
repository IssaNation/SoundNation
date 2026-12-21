using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

public sealed class ChordRiskTests
{
    [Theory]
    [InlineData("F9", ChordRisk.None)]
    [InlineData("F13", ChordRisk.None)]
    [InlineData("Numpad5", ChordRisk.None)]
    [InlineData("NumpadEnter", ChordRisk.None)]
    [InlineData("Mouse4", ChordRisk.None)]
    [InlineData("Mouse3", ChordRisk.None)]
    [InlineData("Ctrl+Alt+F9", ChordRisk.None)]
    [InlineData("Ctrl+Alt+Numpad5", ChordRisk.None)]
    [InlineData("Ctrl+Alt+Space", ChordRisk.None)]
    [InlineData("Ctrl+B", ChordRisk.None)]
    [InlineData("Up", ChordRisk.None)]
    [InlineData("A", ChordRisk.CommonKey)]
    [InlineData("Shift+A", ChordRisk.CommonKey)]
    [InlineData("1", ChordRisk.CommonKey)]
    [InlineData("Space", ChordRisk.CommonKey)]
    [InlineData("Enter", ChordRisk.CommonKey)]
    [InlineData("Escape", ChordRisk.CommonKey)]
    [InlineData("Backspace", ChordRisk.CommonKey)]
    [InlineData("Slash", ChordRisk.CommonKey)]
    [InlineData("RightCtrl", ChordRisk.ModifierKey)]
    [InlineData("Ctrl+LeftShift", ChordRisk.ModifierKey)]
    [InlineData("CapsLock", ChordRisk.LockKey)]
    [InlineData("NumLock", ChordRisk.LockKey)]
    [InlineData("ScrollLock", ChordRisk.LockKey)]
    [InlineData("Ctrl+Mouse1", ChordRisk.ClickButton)]
    [InlineData("Shift+Mouse2", ChordRisk.ClickButton)]
    [InlineData("Ctrl+C", ChordRisk.CommonShortcut)]
    [InlineData("Ctrl+V", ChordRisk.CommonShortcut)]
    [InlineData("Alt+Tab", ChordRisk.CommonShortcut)]
    [InlineData("Alt+F4", ChordRisk.CommonShortcut)]
    [InlineData("Ctrl+Shift+Escape", ChordRisk.CommonShortcut)]
    [InlineData("Ctrl+Alt+Delete", ChordRisk.CommonShortcut)]
    [InlineData("Win+F9", ChordRisk.CommonShortcut)]
    [InlineData("Ctrl+Alt+Win+Q", ChordRisk.CommonShortcut)]
    [InlineData("Ctrl+Alt+Q", ChordRisk.AltGrCharacter)]
    [InlineData("Ctrl+Alt+E", ChordRisk.AltGrCharacter)]
    [InlineData("Ctrl+Alt+2", ChordRisk.AltGrCharacter)]
    [InlineData("Ctrl+Alt+BracketLeft", ChordRisk.AltGrCharacter)]
    [InlineData("Ctrl+Alt+IntlBackslash", ChordRisk.AltGrCharacter)]
    [InlineData("Ctrl+Alt+Shift+A", ChordRisk.AltGrCharacter)]
    public void ChordsAreClassified(string chord, ChordRisk risk)
    {
        var parsed = Chord.Parse(chord);

        Assert.Equal(risk, parsed.Risk);
        Assert.Equal(risk != ChordRisk.None, parsed.IsRisky);
    }

    [Fact]
    public void ModifierlessChordsAreAllowedEvenWhenRisky()
    {
        var chord = Chord.Parse("Space");

        Assert.Equal(HotkeyModifiers.None, chord.Modifiers);
        Assert.True(chord.IsRisky);
    }
}
