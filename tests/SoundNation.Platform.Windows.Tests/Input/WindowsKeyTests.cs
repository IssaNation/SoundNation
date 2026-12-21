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
    [InlineData("F1", 0x70)]
    [InlineData("F10", 0x79)]
    [InlineData("F11", 0x7A)]
    [InlineData("F12", 0x7B)]
    [InlineData("F13", 0x7C)]
    [InlineData("F23", 0x86)]
    [InlineData("F24", 0x87)]
    [InlineData("Numpad0", 0x60)]
    [InlineData("Numpad7", 0x67)]
    [InlineData("NumpadDecimal", 0x6E)]
    [InlineData("NumpadDivide", 0x6F)]
    [InlineData("NumpadMultiply", 0x6A)]
    [InlineData("NumpadSubtract", 0x6D)]
    [InlineData("NumpadAdd", 0x6B)]
    [InlineData("Pause", 0x13)]
    [InlineData("MediaPlayPause", 0xB3)]
    [InlineData("MediaNext", 0xB0)]
    [InlineData("MediaPrevious", 0xB1)]
    [InlineData("MediaStop", 0xB2)]
    [InlineData("VolumeMute", 0xAD)]
    [InlineData("VolumeDown", 0xAE)]
    [InlineData("VolumeUp", 0xAF)]
    [InlineData("NumpadEnter", 0)]
    [InlineData("Enter", 0)]
    [InlineData("Home", 0)]
    [InlineData("Up", 0)]
    [InlineData("Insert", 0)]
    [InlineData("Delete", 0)]
    [InlineData("PrintScreen", 0)]
    [InlineData("SysRq", 0)]
    [InlineData("Q", 0)]
    [InlineData("1", 0)]
    [InlineData("Slash", 0)]
    [InlineData("Space", 0)]
    [InlineData("Escape", 0)]
    [InlineData("NumLock", 0)]
    [InlineData("ScrollLock", 0)]
    [InlineData("Break", 0)]
    [InlineData("RightCtrl", 0)]
    [InlineData("Menu", 0)]
    [InlineData("BrowserHome", 0)]
    public void OnlyKeysWithAVirtualKeyOfTheirOwnCanBeReserved(string key, int virtualKey) =>
        Assert.Equal((uint)virtualKey, VirtualKeyMap.ToReservableVirtualKey(KeyId.Parse(key)));

    [Theory]
    [InlineData("NumpadEnter", "Enter")]
    [InlineData("Home", "Numpad7")]
    [InlineData("Insert", "Numpad0")]
    [InlineData("PrintScreen", "SysRq")]
    public void KeysThatShareAVirtualKeyCannotBeReserved(string key, string sharedWith)
    {
        var layout = VirtualKeyMap.ForegroundLayout();

        Assert.Equal(VirtualKeyMap.ToVirtualKey(KeyId.Parse(key), layout), VirtualKeyMap.ToVirtualKey(KeyId.Parse(sharedWith), layout));
        Assert.Equal(0u, VirtualKeyMap.ToReservableVirtualKey(KeyId.Parse(key)));
    }

    [Fact]
    public void AReservableKeySharesItsVirtualKeyWithNoOtherKey()
    {
        var layout = VirtualKeyMap.ForegroundLayout();
        var keys = Enumerable.Range(1, 255)
            .SelectMany(scanCode => new[] { new KeyId((byte)scanCode, isExtended: false), new KeyId((byte)scanCode, isExtended: true) })
            .ToList();
        var reservable = keys.Where(key => VirtualKeyMap.ToReservableVirtualKey(key) != 0).ToList();

        // F1 to F24, ten keypad digits and five other keypad keys, Pause, seven media and volume keys.
        Assert.Equal(47, reservable.Count);
        foreach (var key in reservable)
        {
            var virtualKey = VirtualKeyMap.ToReservableVirtualKey(key);
            var sharing = keys.Where(other => other != key && VirtualKeyMap.ToVirtualKey(other, layout) == virtualKey).ToList();
            Assert.True(sharing.Count == 0, $"{key} shares virtual key 0x{virtualKey:X2} with {string.Join(", ", sharing)}.");
        }
    }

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
