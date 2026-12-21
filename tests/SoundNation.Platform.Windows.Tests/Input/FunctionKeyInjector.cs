using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SoundNation.Platform.Windows.Tests.Input;

/// <summary>
/// The only input the tests may synthesize: F13 to F24, keys no standard keyboard has, and only while
/// a window of the test process is in front. Never mouse input. Keys left down are released on dispose.
/// </summary>
internal sealed class FunctionKeyInjector : IDisposable
{
    private readonly HashSet<int> _down = [];

    public static ushort VirtualKey(int functionKey)
    {
        Check(functionKey);
        return (ushort)(0x7C + (functionKey - 13));
    }

    public static ushort ScanCode(int functionKey)
    {
        Check(functionKey);
        return functionKey == 24 ? (ushort)0x76 : (ushort)(0x64 + (functionKey - 13));
    }

    /// <summary>
    /// Sends one key event, or throws without sending anything when the window in front is not ours.
    /// </summary>
    public void Send(int functionKey, bool down, nuint extraInformation = 0)
    {
        Check(functionKey);
        if (!ForegroundTestWindow.ForegroundIsThisProcess())
        {
            throw new InvalidOperationException("The window in front is not the test's own; no key was sent.");
        }

        SendUnchecked(functionKey, down, extraInformation);
    }

    /// <summary>
    /// Sends a press and its release.
    /// </summary>
    public void Tap(int functionKey)
    {
        Send(functionKey, down: true);
        Send(functionKey, down: false);
    }

    public void Dispose()
    {
        // Releasing a key the test pressed is always safe, even if the foreground has moved on.
        foreach (var functionKey in _down.ToList())
        {
            SendUnchecked(functionKey, down: false, 0);
        }
    }

    private static void Check(int functionKey)
    {
        if (functionKey is < 13 or > 24)
        {
            throw new ArgumentOutOfRangeException(nameof(functionKey), functionKey, "Only F13 to F24 may be synthesized.");
        }

        if (!Environment.Is64BitProcess)
        {
            throw new PlatformNotSupportedException("INPUT is laid out for 64-bit processes.");
        }
    }

    private void SendUnchecked(int functionKey, bool down, nuint extraInformation)
    {
        var input = new TestNativeMethods.INPUT
        {
            type = TestNativeMethods.InputKeyboard,
            ki = new TestNativeMethods.KEYBDINPUT
            {
                wVk = VirtualKey(functionKey),
                wScan = ScanCode(functionKey),
                dwFlags = down ? 0 : TestNativeMethods.KeyEventKeyUp,
                dwExtraInfo = extraInformation,
            },
        };

        if (TestNativeMethods.SendInput(1, [input], Marshal.SizeOf<TestNativeMethods.INPUT>()) != 1)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "SendInput failed.");
        }

        if (down)
        {
            _down.Add(functionKey);
        }
        else
        {
            _down.Remove(functionKey);
        }
    }
}
