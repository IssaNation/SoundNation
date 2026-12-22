using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

public sealed class TypedCharactersTests
{
    /// <summary>
    /// Asks for keys that do the same in every layout.
    /// </summary>
    /// <param name="chord">The chord.</param>
    /// <param name="expected">Whether it writes a character.</param>
    [Theory]
    [InlineData("Space", true)]
    [InlineData("F5", false)]
    [InlineData("Ctrl+Alt+F5", false)]
    [InlineData("Win+Space", false)]
    public void WhatWritesACharacterIsKnown(string chord, bool expected) =>
        Assert.Equal(expected, TypedCharacters.IsTypedBy(Chord.Parse(chord)));

    [Fact]
    public void ALayoutWithoutAltGrWritesNothingWithCtrlAndAlt()
    {
        const int EnglishUnitedStates = 0x0409_0409;
        Assert.SkipUnless(VirtualKeyMap.ForegroundLayout() == EnglishUnitedStates, "This PC uses another keyboard layout.");

        Assert.False(TypedCharacters.IsTypedBy(Chord.Parse("Ctrl+Alt+K")));
    }
}
