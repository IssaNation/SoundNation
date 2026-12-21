using System.Collections.Concurrent;
using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Lab;

/// <summary>
/// Shows the global hotkeys at work: every key and mouse button event the listener sees, a few sample
/// chords firing, and the window in front with its elevation, until Ctrl+C.
/// </summary>
/// <remarks>
/// This is the one place in SoundNation that prints keys. It prints them to this console only, while it
/// runs, and stores nothing. Events are formatted on the hotkey thread and written by the main thread,
/// so a slow console never holds up the listener.
/// </remarks>
internal static class HotkeysCommand
{
    private static readonly HotkeyBinding[] Samples =
    [
        new("sample.f13", Chord.Parse("F13")),
        new("sample.ctrl-alt-f9", Chord.Parse("Ctrl+Alt+F9")),
        new("sample.numpad5", Chord.Parse("Numpad5")),
        new("sample.pause", Chord.Parse("Pause")),
        new("sample.right-ctrl", Chord.Parse("RightCtrl")),
        new("sample.reserved", Chord.Parse("Ctrl+Alt+F10"), reserved: true),
        new("sample.mouse3", Chord.Parse("Mouse3")),
        new("sample.mouse4", Chord.Parse("Mouse4")),
        new("sample.mouse5", Chord.Parse("Mouse5")),
    ];

    public static int Run(TextWriter output)
    {
        var map = HotkeyMap.Create(Samples, out _);
        using var lines = new BlockingCollection<string>();
        using var hotkeys = new GlobalHotkeys();

        // An action fires inside the matcher, before this command's own handlers see the event behind
        // it, so it waits here to be printed after that event. Used on the hotkey thread only.
        var pendingActions = new List<string>();

        void Post(string line)
        {
            try
            {
                lines.Add(line);
            }
            catch (InvalidOperationException)
            {
                // The run has ended; the line is not needed.
            }
        }

        void PostWithActions(string? line)
        {
            if (line is not null)
            {
                Post(line);
            }

            foreach (var action in pendingActions)
            {
                Post(action);
            }

            pendingActions.Clear();
        }

        void Finish()
        {
            try
            {
                lines.CompleteAdding();
            }
            catch (ObjectDisposedException)
            {
                // Already finished.
            }
        }

        void OnCancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            Finish();
        }

        hotkeys.ActionTriggered += (in HotkeyActionEvent action) =>
            pendingActions.Add($"  action {(action.IsPressed ? "pressed " : "released")} {action.ActionId} ({action.Binding.Chord})");
        hotkeys.Listener.InputReceived += (in RawInputEvent input) => PostWithActions(Describe(input));
        hotkeys.Listener.ForegroundChanged += (_, _) => PostWithActions(DescribeForeground());
        hotkeys.Listener.DevicesChanged += (_, _) => PostWithActions(null);

        WriteIntroduction(output, map);

        Console.CancelKeyPress += OnCancel;
        try
        {
            hotkeys.SetMap(map);
            hotkeys.Start();
            foreach (var reservation in hotkeys.Reservations)
            {
                output.WriteLine($"Reserved through Windows: {reservation.Chord} -> {reservation.Result}");
            }

            output.WriteLine($"Listening (mouse buttons too: {(hotkeys.Listener.ListenToMouse ? "yes" : "no")}). Press Ctrl+C to stop.");
            output.WriteLine(DescribeForeground());
            output.WriteLine();
            if (Console.IsInputRedirected)
            {
                // For scripted runs: a line or the end of standard input also stops the command.
                var reader = new Thread(() =>
                {
                    _ = Console.In.ReadLine();
                    Finish();
                })
                {
                    IsBackground = true,
                    Name = "Lab input",
                };
                reader.Start();
            }

            foreach (var line in lines.GetConsumingEnumerable())
            {
                output.WriteLine(line);
            }

            var statistics = hotkeys.Listener.Statistics;
            output.WriteLine();
            output.WriteLine(
                $"Stopped. Keyboard messages {statistics.KeyboardMessages} ({statistics.IgnoredKeyboardMessages} ignored), " +
                $"mouse messages {statistics.MouseMessages} ({statistics.MouseButtonEvents} button events), " +
                $"reserved hotkey presses {statistics.ReservedHotkeyMessages}, handler failures {statistics.HandlerFailures}.");
        }
        finally
        {
            hotkeys.Dispose();
            Console.CancelKeyPress -= OnCancel;
        }

        return LabCommandLine.Success;
    }

    private static void WriteIntroduction(TextWriter output, HotkeyMap map)
    {
        output.WriteLine("SoundNation Lab: global hotkeys");
        output.WriteLine();
        output.WriteLine("Every key and mouse button you press while this runs is printed here, and only here:");
        output.WriteLine("nothing is stored or written to a file. Mouse movement is not shown.");
        output.WriteLine("Raw Input does not say whether a key was typed or injected by a program (SendInput),");
        output.WriteLine("so each line says 'injected: unknown'. A device of 'none' is a hint of injection, not proof.");
        output.WriteLine();
        output.WriteLine("Sample hotkeys:");
        foreach (var binding in map.Bindings)
        {
            var notes = binding.Reserved ? "  (reserved: the app in front does not get it)" : string.Empty;
            if (binding.Chord.IsRisky)
            {
                notes += $"  (risky: {binding.Chord.Risk})";
            }

            output.WriteLine($"  {binding.Chord,-14} {binding.ActionId}{notes}");
        }

        output.WriteLine();
        output.WriteLine($"SoundNation.Lab runs as administrator: {(ForegroundProcess.IsCurrentProcessElevated ? "yes" : "no")}");
    }

    private static string Describe(in RawInputEvent input)
    {
        var device = input.Device == 0 ? "none" : $"0x{input.Device:X}";
        var direction = input.Input.IsDown ? "down" : "up  ";
        if (input.Input.IsMouse)
        {
            var name = input.Input.MouseButton switch
            {
                HotkeyMouseButton.Left => "Mouse1 (left)",
                HotkeyMouseButton.Right => "Mouse2 (right)",
                HotkeyMouseButton.Middle => "Mouse3 (middle)",
                HotkeyMouseButton.X1 => "Mouse4 (back)",
                _ => "Mouse5 (forward)",
            };
            return $"mouse {direction} {name,-16} {string.Empty,-35} device {device}  injected: unknown";
        }

        var key = input.Input.Key;
        var scanCode = key.IsExtended ? $"0x{key.PrefixedScanCode:X4}" : $"0x{key.ScanCode:X2}";
        var layoutName = KeyDisplayNames.GetName(key);
        var shownName = layoutName is null ? "-" : "\"" + layoutName + "\"";
        var line = $"key   {direction} {key,-16} scan {scanCode,-6}  vk 0x{input.Input.VirtualKey:X2}  {shownName,-14} device {device}  injected: unknown";
        return input.IsReservedHotkey ? line + "  (reserved: press reported by Windows' hotkey message)" : line;
    }

    private static string DescribeForeground()
    {
        var foreground = ForegroundProcess.Query();
        if (foreground is null)
        {
            return "  in front: no window (lock screen or secure desktop)";
        }

        var elevation = foreground.Elevation switch
        {
            ProcessElevation.Elevated => "elevated (administrator)",
            ProcessElevation.NotElevated => "not elevated",
            _ => "elevation unknown",
        };
        var warning = foreground.BlocksHotkeys ? "  -- Windows may keep keys from this console while it is in front" : string.Empty;
        return $"  in front: {foreground.ProcessName ?? "?"} (pid {foreground.ProcessId}), {elevation}{warning}";
    }
}
