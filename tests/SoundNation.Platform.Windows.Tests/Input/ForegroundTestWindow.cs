namespace SoundNation.Platform.Windows.Tests.Input;

/// <summary>
/// A small, empty window of the test process, on its own thread, that takes the foreground so
/// injected keys go to it and nowhere else. It counts the F13 to F24 key presses it receives, to show
/// whether the app in front still gets a key; it ignores every other key.
/// </summary>
internal sealed class ForegroundTestWindow : IDisposable
{
    private const nint VirtualKeyF13 = 0x7C;
    private const nint VirtualKeyF24 = 0x87;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private int _functionKeyPresses;

    public ForegroundTestWindow()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "test window" };
        _thread.Start();
        _ready.Wait();
    }

    public nint Handle { get; private set; }

    public int FunctionKeyPresses => Volatile.Read(ref _functionKeyPresses);

    /// <summary>
    /// Gets a value indicating whether the window in front belongs to this process.
    /// </summary>
    public static bool ForegroundIsThisProcess()
    {
        var window = TestNativeMethods.GetForegroundWindow();
        if (window == 0)
        {
            return false;
        }

        _ = TestNativeMethods.GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Asks for the foreground. Windows may refuse, for example while the user is typing elsewhere.
    /// </summary>
    public bool TryTakeForeground()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            _ = TestNativeMethods.SetForegroundWindow(Handle);
            Thread.Sleep(100);
            if (TestNativeMethods.GetForegroundWindow() == Handle)
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        _ = TestNativeMethods.PostThreadMessageW(_threadId, TestNativeMethods.WmQuit, 0, 0);
        _ = _thread.Join(TimeSpan.FromSeconds(5));
        _ready.Dispose();
    }

    private void Run()
    {
        _threadId = TestNativeMethods.GetCurrentThreadId();

        // The predefined STATIC class needs no window procedure of our own.
        Handle = TestNativeMethods.CreateWindowExW(
            TestNativeMethods.WsExTopmost | TestNativeMethods.WsExToolWindow,
            "STATIC",
            "SoundNation input test",
            TestNativeMethods.WsOverlappedWindow | TestNativeMethods.WsVisible,
            40,
            40,
            320,
            80,
            0,
            0,
            0,
            0);
        _ready.Set();
        if (Handle == 0)
        {
            return;
        }

        while (TestNativeMethods.GetMessageW(out var message, 0, 0, 0) > 0)
        {
            if ((message.message == TestNativeMethods.WmKeyDown || message.message == TestNativeMethods.WmSysKeyDown)
                && message.wParam >= VirtualKeyF13
                && message.wParam <= VirtualKeyF24)
            {
                _ = Interlocked.Increment(ref _functionKeyPresses);
            }

            _ = TestNativeMethods.DispatchMessageW(ref message);
        }

        _ = TestNativeMethods.DestroyWindow(Handle);
    }
}
