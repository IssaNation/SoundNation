using System.Buffers.Binary;
using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

public sealed class RawInputParserTests
{
    private const long Timestamp = 123_456_789;

    // RAWINPUT buffers recorded from GetRawInputData in a 64-bit process, for F13 and F24 typed with
    // SendInput (F24 with dwExtraInfo 0x1234ABCD).
    private const string RecordedF13Down = "0100000028000000000000000000000000000000000000006400000000007C000001000000000000";
    private const string RecordedF13Up = "0100000028000000000000000000000000000000000000006400010000007C000101000000000000";
    private const string RecordedF24Down = "010000002800000000000000000000000000000000000000760000000000870000010000CDAB3412";
    private const string RecordedF24Up = "01000000280000000000000000000000000000000000000076000100000087000101000000000000";

    private const ushort Break = 0x1;
    private const ushort E0 = 0x2;
    private const ushort E1 = 0x4;

    [Fact]
    public void ARecordedKeyPressAndReleaseParse()
    {
        var down = ParseSingle(Convert.FromHexString(RecordedF13Down));
        var up = ParseSingle(Convert.FromHexString(RecordedF13Up));

        Assert.Equal(KeyId.Parse("F13"), down.Input.Key);
        Assert.True(down.Input.IsDown);
        Assert.Equal(0x7C, down.Input.VirtualKey);
        Assert.Equal(Timestamp, down.Input.Timestamp);
        Assert.Equal(0, down.Device);
        Assert.Equal(0u, down.ExtraInformation);
        Assert.False(down.IsReservedHotkey);

        Assert.Equal(KeyId.Parse("F13"), up.Input.Key);
        Assert.False(up.Input.IsDown);
    }

    [Fact]
    public void ARecordedKeyKeepsItsExtraInformation()
    {
        var down = ParseSingle(Convert.FromHexString(RecordedF24Down));
        var up = ParseSingle(Convert.FromHexString(RecordedF24Up));

        Assert.Equal(KeyId.Parse("F24"), down.Input.Key);
        Assert.Equal(0x76, down.Input.Key.ScanCode);
        Assert.Equal(0x87, down.Input.VirtualKey);
        Assert.Equal(0x1234ABCDu, down.ExtraInformation);
        Assert.True(down.Input.IsDown);
        Assert.False(up.Input.IsDown);
    }

    [Theory]
    [InlineData(0x1D, E0, 0x11, "RightCtrl", true)]
    [InlineData(0x1D, E0 | Break, 0x11, "RightCtrl", false)]
    [InlineData(0x1D, 0, 0x11, "LeftCtrl", true)]
    [InlineData(0x38, E0, 0x12, "RightAlt", true)]
    [InlineData(0x1C, E0, 0x0D, "NumpadEnter", true)]
    [InlineData(0x1C, 0, 0x0D, "Enter", true)]
    [InlineData(0x4C, 0, 0x65, "Numpad5", true)]
    [InlineData(0x4C, 0, 0x0C, "Numpad5", true)]
    [InlineData(0x47, E0, 0x24, "Home", true)]
    [InlineData(0x47, 0, 0x24, "Numpad7", true)]
    [InlineData(0x37, E0, 0x2C, "PrintScreen", true)]
    [InlineData(0x37, E0 | Break, 0x2C, "PrintScreen", false)]
    [InlineData(0x54, 0, 0x2C, "SysRq", true)]
    [InlineData(0x46, E0, 0x03, "Break", true)]
    [InlineData(0x5B, E0, 0x5B, "LeftWin", true)]
    [InlineData(0x10, 0, 0x51, "Q", true)]
    public void KeysParseFromScanCodeAndExtendedFlag(int makeCode, int flags, int virtualKey, string expected, bool isDown)
    {
        var input = ParseSingle(Keyboard((ushort)makeCode, (ushort)flags, (ushort)virtualKey));

        Assert.Equal(KeyId.Parse(expected), input.Input.Key);
        Assert.Equal(isDown, input.Input.IsDown);
        Assert.Equal(virtualKey, input.Input.VirtualKey);
    }

    [Fact]
    public void PauseArrivesAsE1LeftCtrlAndBecomesItsOwnKey()
    {
        var down = ParseSingle(Keyboard(0x1D, E1, 0x13));
        var up = ParseSingle(Keyboard(0x1D, E1 | Break, 0x13));

        Assert.Equal(KeyId.Parse("Pause"), down.Input.Key);
        Assert.Equal(new KeyId(0x45, isExtended: false), down.Input.Key);
        Assert.True(down.Input.IsDown);
        Assert.Equal(KeyId.Parse("Pause"), up.Input.Key);
        Assert.False(up.Input.IsDown);
    }

    [Fact]
    public void NumLockGetsTheExtendedFlagSoItDiffersFromPause()
    {
        var numLock = ParseSingle(Keyboard(0x45, 0, 0x90));

        Assert.Equal(KeyId.Parse("NumLock"), numLock.Input.Key);
        Assert.Equal(new KeyId(0x45, isExtended: true), numLock.Input.Key);
        Assert.NotEqual(KeyId.Parse("Pause"), numLock.Input.Key);
    }

    [Theory]
    [InlineData(0x2A, E0, 0xFF)] // The fake Left Shift that Print Screen and Num Lock-off arrows send first.
    [InlineData(0x2A, E0 | Break, 0xFF)]
    [InlineData(0x45, 0, 0xFF)] // The second half of the Pause sequence.
    [InlineData(0xFF, 0, 0xFF)] // Keyboard overrun.
    [InlineData(0xFF, 0, 0x41)]
    [InlineData(0x1D, E1, 0x11)] // E1 with anything but Pause.
    [InlineData(0x100, 0, 0x41)] // Not a one-byte scan code.
    public void FakeAndOverrunKeysAreIgnored(int makeCode, int flags, int virtualKey)
    {
        var count = Parse(Keyboard((ushort)makeCode, (ushort)flags, (ushort)virtualKey), out var events, out var deviceType);

        Assert.Equal(0, count);
        Assert.Equal(RawInputParser.TypeKeyboard, deviceType);
        Assert.True(events[0].Input.Key.IsNone);
    }

    [Fact]
    public void AKeyWithoutAScanCodeIsLookedUpByItsVirtualKey()
    {
        var mediaPlayPause = new KeyId(0x22, isExtended: true);
        ushort asked = 0;
        var count = Parse(
            Keyboard(0, 0, 0xB3),
            out var events,
            out _,
            virtualKey =>
            {
                asked = virtualKey;
                return mediaPlayPause;
            });

        Assert.Equal(1, count);
        Assert.Equal(0xB3, asked);
        Assert.Equal(mediaPlayPause, events[0].Input.Key);
    }

    [Fact]
    public void AKeyWithoutAScanCodeIsIgnoredWhenItCannotBeLookedUp()
    {
        Assert.Equal(0, Parse(Keyboard(0, 0, 0xB3), out _, out _));
        Assert.Equal(0, Parse(Keyboard(0, 0, 0xB3), out _, out _, _ => KeyId.None));
    }

    [Fact]
    public void TheDeviceHandleIsKept()
    {
        var input = ParseSingle(Keyboard(0x64, 0, 0x7C, device: 0x0001_2345_6789));

        Assert.Equal(0x0001_2345_6789L, input.Device);
    }

    [Fact]
    public void A32BitBufferParses()
    {
        var buffer = Keyboard(0x1D, E0 | Break, 0x11, extraInformation: 7, device: 0x4321, pointerSize: 4);

        var events = new RawInputEvent[RawInputParser.MaxEventsPerMessage];
        var count = RawInputParser.Parse(buffer, pointerSize: 4, Timestamp, null, events, out var deviceType);

        Assert.Equal(16, RawInputParser.HeaderSize(4));
        Assert.Equal(24, RawInputParser.HeaderSize(8));
        Assert.Equal(1, count);
        Assert.Equal(RawInputParser.TypeKeyboard, deviceType);
        Assert.Equal(KeyId.Parse("RightCtrl"), events[0].Input.Key);
        Assert.False(events[0].Input.IsDown);
        Assert.Equal(0x4321, events[0].Device);
        Assert.Equal(7u, events[0].ExtraInformation);
    }

    [Fact]
    public void AShortBufferProducesNothing()
    {
        var full = Keyboard(0x64, 0, 0x7C);

        Assert.Equal(0, Parse(full.AsSpan(0, 20).ToArray(), out _, out var noHeader));
        Assert.Equal(uint.MaxValue, noHeader);
        Assert.Equal(0, Parse(full.AsSpan(0, 30).ToArray(), out _, out var shortKeyboard));
        Assert.Equal(RawInputParser.TypeKeyboard, shortKeyboard);
        Assert.Equal(0, Parse([], out _, out _));
    }

    [Fact]
    public void OtherHidInputIsIgnored()
    {
        var buffer = Keyboard(0x64, 0, 0x7C);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 2);

        Assert.Equal(0, Parse(buffer, out _, out var deviceType));
        Assert.Equal(2u, deviceType);
    }

    [Theory]
    [InlineData(0x0000)] // Movement only.
    [InlineData(0x0400)] // Wheel.
    [InlineData(0x0800)] // Horizontal wheel.
    [InlineData(0x0C00)]
    public void MouseMovementAndWheelProduceNothing(int buttonFlags)
    {
        var count = Parse(Mouse((ushort)buttonFlags, lastX: 12, lastY: -3), out _, out var deviceType);

        Assert.Equal(0, count);
        Assert.Equal(RawInputParser.TypeMouse, deviceType);
    }

    [Theory]
    [InlineData(0x0001, HotkeyMouseButton.Left, true)]
    [InlineData(0x0002, HotkeyMouseButton.Left, false)]
    [InlineData(0x0004, HotkeyMouseButton.Right, true)]
    [InlineData(0x0008, HotkeyMouseButton.Right, false)]
    [InlineData(0x0010, HotkeyMouseButton.Middle, true)]
    [InlineData(0x0020, HotkeyMouseButton.Middle, false)]
    [InlineData(0x0040, HotkeyMouseButton.X1, true)]
    [InlineData(0x0080, HotkeyMouseButton.X1, false)]
    [InlineData(0x0100, HotkeyMouseButton.X2, true)]
    [InlineData(0x0200, HotkeyMouseButton.X2, false)]
    [InlineData(0x0440, HotkeyMouseButton.X1, true)] // With a wheel turn in the same report.
    public void MouseButtonsParse(int buttonFlags, HotkeyMouseButton button, bool isDown)
    {
        var input = ParseSingle(Mouse((ushort)buttonFlags, lastX: 5, extraInformation: 99, device: 0x77));

        Assert.Equal(button, input.Input.MouseButton);
        Assert.True(input.Input.Key.IsNone);
        Assert.Equal(isDown, input.Input.IsDown);
        Assert.Equal(0x77, input.Device);
        Assert.Equal(99u, input.ExtraInformation);
        Assert.Equal(Timestamp, input.Input.Timestamp);
    }

    [Fact]
    public void OneMouseReportCanCarrySeveralButtons()
    {
        var count = Parse(Mouse(0x0010 | 0x0080), out var events, out _);

        Assert.Equal(2, count);
        Assert.Equal((HotkeyMouseButton.Middle, true), (events[0].Input.MouseButton, events[0].Input.IsDown));
        Assert.Equal((HotkeyMouseButton.X1, false), (events[1].Input.MouseButton, events[1].Input.IsDown));
    }

    [Fact]
    public void EveryButtonFlagAtOnceFitsTheEventBuffer()
    {
        var count = Parse(Mouse(0x03FF), out var events, out _);

        Assert.Equal(RawInputParser.MaxEventsPerMessage, count);
        for (var index = 0; index < count; index++)
        {
            Assert.Equal((HotkeyMouseButton)((index / 2) + 1), events[index].Input.MouseButton);
            Assert.Equal(index % 2 == 0, events[index].Input.IsDown);
        }
    }

    [Fact]
    public void EventsDoNotDescribeTheKeyWhenPrinted()
    {
        var input = ParseSingle(Convert.FromHexString(RecordedF13Down));

        Assert.Equal(typeof(RawInputEvent).FullName, input.ToString());
        Assert.Equal(typeof(InputEvent).FullName, input.Input.ToString());
    }

    private static RawInputEvent ParseSingle(byte[] buffer)
    {
        var count = Parse(buffer, out var events, out _);
        Assert.Equal(1, count);
        return events[0];
    }

    private static int Parse(byte[] buffer, out RawInputEvent[] events, out uint deviceType, Func<ushort, KeyId>? mapVirtualKey = null)
    {
        events = new RawInputEvent[RawInputParser.MaxEventsPerMessage];
        return RawInputParser.Parse(buffer, pointerSize: 8, Timestamp, mapVirtualKey, events, out deviceType);
    }

    private static byte[] Keyboard(ushort makeCode, ushort flags, ushort virtualKey, uint extraInformation = 0, long device = 0, int pointerSize = 8)
    {
        var headerSize = RawInputParser.HeaderSize(pointerSize);
        var buffer = Header(RawInputParser.TypeKeyboard, headerSize + 16, device, pointerSize);
        var data = buffer.AsSpan(headerSize);
        BinaryPrimitives.WriteUInt16LittleEndian(data, makeCode);
        BinaryPrimitives.WriteUInt16LittleEndian(data[2..], flags);
        BinaryPrimitives.WriteUInt16LittleEndian(data[6..], virtualKey);
        BinaryPrimitives.WriteUInt32LittleEndian(data[8..], (flags & Break) == 0 ? 0x100u : 0x101u);
        BinaryPrimitives.WriteUInt32LittleEndian(data[12..], extraInformation);
        return buffer;
    }

    private static byte[] Mouse(ushort buttonFlags, int lastX = 0, int lastY = 0, uint extraInformation = 0, long device = 0)
    {
        var headerSize = RawInputParser.HeaderSize(8);
        var buffer = Header(RawInputParser.TypeMouse, headerSize + 24, device, 8);
        var data = buffer.AsSpan(headerSize);
        BinaryPrimitives.WriteUInt16LittleEndian(data[4..], buttonFlags);
        BinaryPrimitives.WriteInt32LittleEndian(data[12..], lastX);
        BinaryPrimitives.WriteInt32LittleEndian(data[16..], lastY);
        BinaryPrimitives.WriteUInt32LittleEndian(data[20..], extraInformation);
        return buffer;
    }

    private static byte[] Header(uint type, int size, long device, int pointerSize)
    {
        var buffer = new byte[size];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, type);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), (uint)size);
        if (pointerSize == 8)
        {
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(8), device);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(8), (int)device);
        }

        return buffer;
    }
}
