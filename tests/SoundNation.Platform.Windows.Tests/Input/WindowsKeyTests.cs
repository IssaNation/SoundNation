using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

public sealed class WindowsKeyTests
{
    [Theory]
    [InlineData("F13", 0x7C)]
    [InlineData("F24", 0x87)]
    [InlineData("F9", 0x78)]
    [InlineData("Pause", 0x13)]
    [InlineData("NumLock", 0x90)]
    [InlineData("RightCtrl", 0xA3)]
    [InlineData("LeftCtrl", 0xA2)]
    [InlineData("RightShift", 0xA1)]
    [InlineData("LeftWin", 0x5B)]
    [InlineData("Home", 0x24)]
    [InlineData("Escape", 0x1B)]
    public void LayoutIndependentKeysMapToTheirVirtualKey(string key, int virtualKey) =>
        Assert.Equal((uint)virtualKey, VirtualKeyMap.ToVirtualKey(KeyId.Parse(key), VirtualKeyMap.ForegroundLayout()));

    [Theory]
    [InlineData("Numpad0", 0x60)]
    [InlineData("Numpad5", 0x65)]
    [InlineData("Numpad9", 0x69)]
    [InlineData("NumpadDecimal", 0x6E)]
    [InlineData("Home", 0)]
    [InlineData("F13", 0)]
    public void KeypadKeysAlsoHaveTheirNumLockVirtualKey(string key, int virtualKey) =>
        Assert.Equal((uint)virtualKey, VirtualKeyMap.ToNumpadVirtualKey(KeyId.Parse(key)));

    [Theory]
    [InlineData(0x7C, "F13")]
    [InlineData(0x87, "F24")]
    [InlineData(0xA3, "RightCtrl")]
    public void VirtualKeysMapBackToTheirKey(int virtualKey, string key) =>
        Assert.Equal(KeyId.Parse(key), VirtualKeyMap.FromVirtualKey((ushort)virtualKey));

    [Fact]
    public void AVirtualKeyWithoutAScanCodeMapsToNoKey() =>
        Assert.True(VirtualKeyMap.FromVirtualKey(0).IsNone);

    [Fact]
    public void TheLayoutNamesKeysForDisplay()
    {
        var pause = KeyDisplayNames.GetName(KeyId.Parse("Pause"));
        var numLock = KeyDisplayNames.GetName(KeyId.Parse("NumLock"));

        Assert.Equal("F1", KeyDisplayNames.GetName(KeyId.Parse("F1")));
        Assert.False(string.IsNullOrEmpty(pause));
        Assert.False(string.IsNullOrEmpty(numLock));
        Assert.NotEqual(pause, numLock);
        Assert.Null(KeyDisplayNames.GetName(KeyId.None));
    }
}
