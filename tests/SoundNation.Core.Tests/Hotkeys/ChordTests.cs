using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

public sealed class ChordTests
{
    [Theory]
    [InlineData("Ctrl+Alt+F9")]
    [InlineData("Numpad5")]
    [InlineData("Mouse4")]
    [InlineData("Mouse5")]
    [InlineData("Mouse3")]
    [InlineData("Shift+Mouse1")]
    [InlineData("Ctrl+Mouse2")]
    [InlineData("RightCtrl")]
    [InlineData("Ctrl+Alt+Shift+Win+Scan0xE05A")]
    [InlineData("Shift+Win+S")]
    [InlineData("Alt+NumpadEnter")]
    [InlineData("Pause")]
    public void CanonicalTextRoundTrips(string text)
    {
        var chord = Chord.Parse(text);

        Assert.Equal(text, chord.ToString());
        Assert.Equal(chord, Chord.Parse(chord.ToString()));
    }

    [Theory]
    [InlineData("Alt+Ctrl+F9", "Ctrl+Alt+F9")]
    [InlineData("win+shift+ctrl+alt+a", "Ctrl+Alt+Shift+Win+A")]
    [InlineData(" Ctrl + F9 ", "Ctrl+F9")]
    [InlineData("Control+Windows+F1", "Ctrl+Win+F1")]
    [InlineData("mouse4", "Mouse4")]
    public void ParsingNormalizesOrderCaseSpacingAndAliases(string text, string canonical) =>
        Assert.Equal(canonical, Chord.Parse(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+")]
    [InlineData("+F9")]
    [InlineData("Ctrl++F9")]
    [InlineData("Ctrl+Ctrl+F9")]
    [InlineData("F9+Ctrl")]
    [InlineData("Hyper+F9")]
    [InlineData("Mouse1")]
    [InlineData("Mouse2")]
    [InlineData("Mouse0")]
    [InlineData("Mouse6")]
    [InlineData("Ctrl+NotAKey")]
    public void ParsingRejectsInvalidChords(string text)
    {
        Assert.False(Chord.TryParse(text, out var chord));
        Assert.True(chord.IsEmpty);
        Assert.Throws<FormatException>(() => Chord.Parse(text));
    }

    [Fact]
    public void EveryKeyWithEveryModifierSetRoundTrips()
    {
        for (var slot = 1; slot < 512; slot++)
        {
            if ((slot & 0xFF) == 0)
            {
                continue;
            }

            var key = new KeyId((byte)(slot & 0xFF), isExtended: slot >= 256);
            for (var modifiers = 0; modifiers < 16; modifiers++)
            {
                var chord = Chord.ForKey(key, (HotkeyModifiers)modifiers);

                Assert.True(Chord.TryParse(chord.ToString(), out var parsed), chord.ToString());
                Assert.Equal(chord, parsed);
            }
        }
    }

    [Fact]
    public void EqualityCoversModifiersKeyAndButton()
    {
        Assert.Equal(Chord.Parse("Ctrl+F9"), Chord.ForKey(KeyId.Parse("F9"), HotkeyModifiers.Ctrl));
        Assert.NotEqual(Chord.Parse("Ctrl+F9"), Chord.Parse("Alt+F9"));
        Assert.NotEqual(Chord.Parse("F9"), Chord.Parse("F10"));
        Assert.NotEqual(Chord.Parse("Mouse4"), Chord.Parse("Mouse5"));
        Assert.True(Chord.Parse("Ctrl+F9") == Chord.Parse("ctrl+f9"));
        Assert.Equal(Chord.Parse("Ctrl+F9").GetHashCode(), Chord.Parse("ctrl+f9").GetHashCode());
    }

    [Fact]
    public void TheLeftAndRightButtonsNeedAModifier()
    {
        Assert.Throws<ArgumentException>(() => Chord.ForMouseButton(HotkeyMouseButton.Left));
        Assert.Throws<ArgumentException>(() => Chord.ForMouseButton(HotkeyMouseButton.Right));
        Assert.Equal("Ctrl+Mouse1", Chord.ForMouseButton(HotkeyMouseButton.Left, HotkeyModifiers.Ctrl).ToString());
        Assert.Equal("Mouse3", Chord.ForMouseButton(HotkeyMouseButton.Middle).ToString());
    }

    [Fact]
    public void FactoriesRejectEmptyTriggersAndUnknownModifiers()
    {
        Assert.Throws<ArgumentException>(() => Chord.ForKey(KeyId.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chord.ForMouseButton(HotkeyMouseButton.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chord.ForKey(KeyId.Parse("F9"), (HotkeyModifiers)16));
    }

    [Fact]
    public void TheEmptyChordIsDefault()
    {
        Assert.True(default(Chord).IsEmpty);
        Assert.Equal(string.Empty, default(Chord).ToString());
        Assert.False(Chord.Parse("F9").IsEmpty);
        Assert.True(Chord.Parse("Mouse4").IsMouse);
        Assert.False(Chord.Parse("F9").IsMouse);
    }
}
