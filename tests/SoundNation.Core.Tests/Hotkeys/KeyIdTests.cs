using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

public sealed class KeyIdTests
{
    public static TheoryData<string, int, bool> NamedKeys => new()
    {
        { "Escape", 0x01, false },
        { "1", 0x02, false },
        { "A", 0x1E, false },
        { "Q", 0x10, false },
        { "Enter", 0x1C, false },
        { "NumpadEnter", 0x1C, true },
        { "LeftCtrl", 0x1D, false },
        { "RightCtrl", 0x1D, true },
        { "LeftWin", 0x5B, true },
        { "F9", 0x43, false },
        { "F12", 0x58, false },
        { "F13", 0x64, false },
        { "F24", 0x76, false },
        { "Numpad5", 0x4C, false },
        { "Numpad7", 0x47, false },
        { "Home", 0x47, true },
        { "Pause", 0x45, false },
        { "NumLock", 0x45, true },
        { "PrintScreen", 0x37, true },
        { "NumpadMultiply", 0x37, false },
        { "Break", 0x46, true },
        { "ScrollLock", 0x46, false },
        { "Up", 0x48, true },
        { "Space", 0x39, false },
        { "VolumeUp", 0x30, true },
    };

    [Theory]
    [MemberData(nameof(NamedKeys))]
    public void NamedKeysFormatAndParseByScanCode(string name, int scanCode, bool extended)
    {
        var key = new KeyId((byte)scanCode, extended);

        Assert.Equal(name, key.ToString());
        Assert.Equal(key, KeyId.Parse(name));
    }

    [Fact]
    public void EveryScanCodeRoundTripsThroughItsName()
    {
        for (var slot = 0; slot < 512; slot++)
        {
            if ((slot & 0xFF) == 0)
            {
                continue;
            }

            var key = new KeyId((byte)(slot & 0xFF), isExtended: slot >= 256);
            var text = key.ToString();

            Assert.True(KeyId.TryParse(text, out var parsed), text);
            Assert.Equal(key, parsed);
        }
    }

    [Fact]
    public void KeysWithoutANameAreWrittenAsTheirScanCode()
    {
        Assert.Equal("Scan0x5A", new KeyId(0x5A, isExtended: false).ToString());
        Assert.Equal("Scan0xE05A", new KeyId(0x5A, isExtended: true).ToString());
        Assert.Equal(new KeyId(0x5A, isExtended: true), KeyId.Parse("scan0xe05a"));
    }

    [Fact]
    public void PauseAndNumLockAreDifferentKeys()
    {
        Assert.NotEqual(KeyId.Parse("Pause"), KeyId.Parse("NumLock"));
        Assert.NotEqual(KeyId.Parse("Pause").GetHashCode(), KeyId.Parse("NumLock").GetHashCode());
    }

    [Theory]
    [InlineData("f9")]
    [InlineData("NUMPAD5")]
    [InlineData(" F9 ")]
    public void ParsingIgnoresCaseAndSurroundingSpaces(string text)
    {
        Assert.True(KeyId.TryParse(text, out var key));
        Assert.False(key.IsNone);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("F25")]
    [InlineData("Scan0x00")]
    [InlineData("Scan0x5")]
    [InlineData("Scan0xE15A")]
    [InlineData("Scan0xZZ")]
    [InlineData("Mouse4")]
    public void ParsingRejectsTextThatIsNotAKey(string text)
    {
        Assert.False(KeyId.TryParse(text, out var key));
        Assert.True(key.IsNone);
        Assert.Throws<FormatException>(() => KeyId.Parse(text));
    }

    [Fact]
    public void ScanCodeZeroIsNotAKey()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyId(0, isExtended: false));
        Assert.True(default(KeyId).IsNone);
        Assert.Equal(string.Empty, KeyId.None.ToString());
    }

    [Fact]
    public void PrefixedScanCodeShowsTheE0Prefix()
    {
        Assert.Equal(0xE01D, KeyId.Parse("RightCtrl").PrefixedScanCode);
        Assert.Equal(0x1D, KeyId.Parse("LeftCtrl").PrefixedScanCode);
    }

    [Theory]
    [InlineData("LeftCtrl", true)]
    [InlineData("RightAlt", true)]
    [InlineData("RightWin", true)]
    [InlineData("RightShift", true)]
    [InlineData("CapsLock", false)]
    [InlineData("A", false)]
    public void ModifierKeysAreRecognized(string name, bool isModifier) =>
        Assert.Equal(isModifier, KeyId.Parse(name).IsModifier);
}
