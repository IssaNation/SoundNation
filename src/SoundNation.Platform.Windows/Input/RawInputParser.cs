using System.Buffers.Binary;
using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Reads the <c>RAWINPUT</c> structure that <c>GetRawInputData</c> returns for a <c>WM_INPUT</c>
/// message. Pure byte parsing with no Windows calls, so recorded buffers can be tested anywhere.
/// </summary>
/// <remarks>
/// Layout: <c>RAWINPUTHEADER</c> (type, size, device handle, wParam: 8 bytes plus two pointers),
/// then <c>RAWKEYBOARD</c> (16 bytes) or <c>RAWMOUSE</c> (24 bytes).
/// </remarks>
internal static class RawInputParser
{
    public const int MaxEventsPerMessage = 10;

    public const uint TypeMouse = 0;
    public const uint TypeKeyboard = 1;

    private const int KeyboardSize = 16;
    private const int MouseSize = 24;

    private const ushort KeyBreak = 0x0001;
    private const ushort KeyE0 = 0x0002;
    private const ushort KeyE1 = 0x0004;
    private const ushort OverrunMakeCode = 0x00FF;
    private const ushort NoVirtualKey = 0x00FF;
    private const ushort VirtualKeyPause = 0x13;
    private const ushort VirtualKeyNumLock = 0x90;
    private const byte ScanCodeNumLockAndPause = 0x45;
    private const int AllButtonFlags = 0x03FF;

    /// <summary>
    /// Gets the size of <c>RAWINPUTHEADER</c> in a process with pointers of <paramref name="pointerSize"/> bytes.
    /// </summary>
    public static int HeaderSize(int pointerSize) => 8 + (2 * pointerSize);

    /// <summary>
    /// Reads the key or mouse button events in one <c>RAWINPUT</c> structure. Mouse movement and wheel
    /// input produce no events and cost one comparison.
    /// </summary>
    /// <param name="rawInput">The bytes <c>GetRawInputData</c> wrote.</param>
    /// <param name="pointerSize">The pointer size of the process that read them: 8 for 64-bit, 4 for 32-bit.</param>
    /// <param name="timestamp">When the message arrived, in <see cref="System.Diagnostics.Stopwatch"/> ticks.</param>
    /// <param name="mapVirtualKey">
    /// Finds the key for a virtual-key code, for the few keys (some media keys) that arrive with scan code 0.
    /// Without it, such keys are ignored.
    /// </param>
    /// <param name="events">Receives the events; needs room for <see cref="MaxEventsPerMessage"/>.</param>
    /// <param name="deviceType">The <c>RIM_TYPE</c> of the input, or <see cref="uint.MaxValue"/> when the buffer is too short.</param>
    /// <returns>The number of events written.</returns>
    public static int Parse(
        ReadOnlySpan<byte> rawInput,
        int pointerSize,
        long timestamp,
        Func<ushort, KeyId>? mapVirtualKey,
        Span<RawInputEvent> events,
        out uint deviceType)
    {
        var headerSize = HeaderSize(pointerSize);
        if (rawInput.Length < headerSize)
        {
            deviceType = uint.MaxValue;
            return 0;
        }

        deviceType = BinaryPrimitives.ReadUInt32LittleEndian(rawInput);
        var device = pointerSize == 8
            ? (nint)BinaryPrimitives.ReadInt64LittleEndian(rawInput[8..])
            : BinaryPrimitives.ReadInt32LittleEndian(rawInput[8..]);
        var data = rawInput[headerSize..];

        return deviceType switch
        {
            TypeKeyboard when data.Length >= KeyboardSize => ParseKeyboard(data, device, timestamp, mapVirtualKey, events),
            TypeMouse when data.Length >= MouseSize => ParseMouse(data, device, timestamp, events),
            _ => 0,
        };
    }

    private static int ParseKeyboard(ReadOnlySpan<byte> data, nint device, long timestamp, Func<ushort, KeyId>? mapVirtualKey, Span<RawInputEvent> events)
    {
        var makeCode = BinaryPrimitives.ReadUInt16LittleEndian(data);
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        var virtualKey = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
        var extraInformation = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);

        // Overrun: too many keys at once. Virtual key 0xFF: a fake key that is part of an escape
        // sequence, such as the Shift that Print Screen and the Num Lock-off arrow keys send first.
        if (makeCode == OverrunMakeCode || virtualKey >= NoVirtualKey || makeCode > 0xFF)
        {
            return 0;
        }

        KeyId key;
        if ((flags & KeyE1) != 0)
        {
            // E1 is used only by Pause, which Raw Input reports as E1 1D (the Left Ctrl scan code).
            if (virtualKey != VirtualKeyPause)
            {
                return 0;
            }

            key = new KeyId(ScanCodeNumLockAndPause, isExtended: false);
        }
        else if (virtualKey == VirtualKeyNumLock)
        {
            // Raw Input reports Num Lock as 0x45 without E0; Windows' own convention adds the flag,
            // which keeps it apart from Pause.
            key = new KeyId(ScanCodeNumLockAndPause, isExtended: true);
        }
        else if (makeCode == 0)
        {
            key = mapVirtualKey?.Invoke(virtualKey) ?? KeyId.None;
            if (key.IsNone)
            {
                return 0;
            }
        }
        else
        {
            key = new KeyId((byte)makeCode, isExtended: (flags & KeyE0) != 0);
        }

        var isDown = (flags & KeyBreak) == 0;
        events[0] = new RawInputEvent(InputEvent.ForKey(key, isDown, timestamp, virtualKey), device, extraInformation);
        return 1;
    }

    private static int ParseMouse(ReadOnlySpan<byte> data, nint device, long timestamp, Span<RawInputEvent> events)
    {
        // usFlags (2 bytes) and padding, then usButtonFlags at offset 4.
        var buttonFlags = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        if ((buttonFlags & AllButtonFlags) == 0)
        {
            return 0;
        }

        var extraInformation = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
        var count = 0;
        for (var button = HotkeyMouseButton.Left; button <= HotkeyMouseButton.X2; button++)
        {
            // Each button has a down bit followed by an up bit: 0x0001/0x0002 for Left up to
            // 0x0100/0x0200 for X2. One message can carry several buttons.
            var downBit = 1 << (2 * ((int)button - 1));
            if ((buttonFlags & downBit) != 0)
            {
                events[count++] = new RawInputEvent(InputEvent.ForMouseButton(button, isDown: true, timestamp), device, extraInformation);
            }

            if ((buttonFlags & (downBit << 1)) != 0)
            {
                events[count++] = new RawInputEvent(InputEvent.ForMouseButton(button, isDown: false, timestamp), device, extraInformation);
            }
        }

        return count;
    }
}
