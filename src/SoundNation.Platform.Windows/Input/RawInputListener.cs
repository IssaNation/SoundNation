using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SoundNation.Core.Hotkeys;

namespace SoundNation.Platform.Windows.Input;

/// <summary>
/// Watches the keyboard, and optionally the mouse buttons, for the whole session through Raw Input,
/// on a dedicated thread with a message-only window. Keys are watched, not taken: the app in front
/// still gets every key, and nothing is loaded into other processes.
/// </summary>
/// <remarks>
/// <para>
/// Every event is raised on the listener's own thread, without allocating. Handlers must return quickly.
/// </para>
/// <para>
/// Privacy: the listener stores and logs no key. It passes each event to its subscribers and forgets it;
/// <see cref="Statistics"/> counts messages only.
/// </para>
/// <para>
/// Windows delivers Raw Input to one window per device type and process, so only one listener can run
/// in a process at a time.
/// </para>
/// </remarks>
public sealed unsafe class RawInputListener : IDisposable
{
    private const uint WmAppWork = InputNativeMethods.WmApp + 1;
    private const uint WmAppStop = InputNativeMethods.WmApp + 2;
    private const int RawInputBufferSize = 64;

    // New -> Starting -> Running -> Stopping -> Stopped. Only a Running listener takes calls from other
    // threads: before that its thread has no message loop to run them, and after it no longer will.
    private const int StateNew = 0;
    private const int StateStarting = 1;
    private const int StateRunning = 2;
    private const int StateStopping = 3;
    private const int StateStopped = 4;

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);
    private static readonly Func<ushort, KeyId> MapVirtualKey = VirtualKeyMap.FromVirtualKey;

    [ThreadStatic]
    private static RawInputListener? _current;

    private static int _running;
    private static int _classCounter;

    // Guards the state changes, and the mouse setting against the change to Running.
    private readonly Lock _gate = new();
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly Dictionary<Chord, int> _reservations = [];
    private readonly Dictionary<int, Chord> _reservedChords = [];
    private Thread? _thread;
    private nint _window;
    private uint _nativeThreadId;
    private int _state;
    private bool _listenToMouse;
    private bool _mouseRegistered;
    private int _nextReservationId = 1;

    private long _keyboardMessages;
    private long _ignoredKeyboardMessages;
    private long _mouseMessages;
    private long _mouseButtonEvents;
    private long _reservedHotkeyMessages;
    private long _handlerFailures;

    /// <summary>
    /// Raised on the listener thread for every key, and for every mouse button while
    /// <see cref="ListenToMouse"/> is on. Mouse movement is never raised.
    /// </summary>
    public event RawInputHandler? InputReceived;

    /// <summary>
    /// Raised on the listener thread when the window in front changes or the desktop switches (the lock
    /// screen, a UAC prompt). Key releases can be lost across these, so it is the moment to resync.
    /// </summary>
    public event EventHandler? ForegroundChanged;

    /// <summary>
    /// Raised on the listener thread when a keyboard or mouse is connected or removed.
    /// </summary>
    public event EventHandler? DevicesChanged;

    /// <summary>
    /// Gets a value indicating whether the listener thread is running and takes calls: from the end of
    /// <see cref="Start"/> until the listener is stopped.
    /// </summary>
    public bool IsRunning => Volatile.Read(ref _state) == StateRunning;

    /// <summary>
    /// Gets the Windows ID of the listener thread, or 0 before <see cref="Start"/>.
    /// </summary>
    public int NativeThreadId => (int)Volatile.Read(ref _nativeThreadId);

    /// <summary>
    /// Gets or sets a value indicating whether mouse buttons are watched. Off by default: watching the
    /// mouse also wakes the listener for every mouse movement report, so it is worth it only while a
    /// mouse chord is bound. It can be changed at any time.
    /// </summary>
    public bool ListenToMouse
    {
        get => Volatile.Read(ref _listenToMouse);
        set
        {
            // A listener still starting applies the setting itself once it runs.
            bool isRunning;
            lock (_gate)
            {
                Volatile.Write(ref _listenToMouse, value);
                isRunning = _state == StateRunning;
            }

            if (isRunning)
            {
                Invoke(UpdateMouseRegistration);
            }
        }
    }

    /// <summary>
    /// Gets the message counters.
    /// </summary>
    public RawInputStatistics Statistics => new(
        Volatile.Read(ref _keyboardMessages),
        Volatile.Read(ref _ignoredKeyboardMessages),
        Volatile.Read(ref _mouseMessages),
        Volatile.Read(ref _mouseButtonEvents),
        Volatile.Read(ref _reservedHotkeyMessages),
        Volatile.Read(ref _handlerFailures));

    /// <summary>
    /// Gets the last exception an event handler threw, which the listener caught so the thread keeps running.
    /// </summary>
    public Exception? LastHandlerFailure { get; private set; }

    private bool IsOnListenerThread => _thread is not null && Environment.CurrentManagedThreadId == _thread.ManagedThreadId;

    /// <summary>
    /// Starts the listener thread and registers for Raw Input. Returns once input is flowing.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The listener was started before, another listener runs in this process, or the listener was
    /// disposed while it started.
    /// </exception>
    /// <exception cref="Win32Exception">Windows refused the window or the Raw Input registration.</exception>
    /// <exception cref="TimeoutException">The listener thread did not get ready in time; it is stopped.</exception>
    public void Start()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_state != StateNew)
            {
                throw new InvalidOperationException("A listener can be started only once.");
            }

            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            {
                Volatile.Write(ref _state, StateStopped);
                throw new InvalidOperationException(
                    "Another RawInputListener is running in this process. Windows delivers Raw Input to one window per device type and process.");
            }

            // The thread itself moves on to Running once its message loop can take calls.
            Volatile.Write(ref _state, StateStarting);
            _thread = new Thread(() => Run(ready))
            {
                IsBackground = true,
                Name = "SoundNation hotkeys",
                Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
        }

        try
        {
            ready.Task.WaitAsync(CallTimeout).GetAwaiter().GetResult();
        }
        catch
        {
            Stop();
            throw;
        }
    }

    /// <summary>
    /// Reserves a keyboard chord through Windows (<c>RegisterHotKey</c>), so the app in front no longer
    /// receives its key press. Windows then keeps the press from Raw Input too, so the listener raises
    /// it from Windows' hotkey message instead (<see cref="RawInputEvent.IsReservedHotkey"/>); the
    /// release still arrives as Raw Input. Reserving a chord this listener already reserved succeeds.
    /// </summary>
    /// <remarks>
    /// Only chords on F1 to F24, the keypad keys other than Enter, Pause and the media and volume keys
    /// can be reserved. Windows tells reserved keys apart only by virtual key, and every other key shares
    /// its virtual key with another key or changes it with the keyboard layout.
    /// </remarks>
    /// <param name="chord">The chord.</param>
    /// <returns>
    /// Whether Windows reserved it; <see cref="HotkeyReservationResult.InUse"/> when another app holds it,
    /// <see cref="HotkeyReservationResult.NotSupported"/> for a key that cannot be reserved.
    /// </returns>
    public HotkeyReservationResult Reserve(Chord chord) =>
        IsRunning ? Invoke(() => ReserveOnThread(chord)) : HotkeyReservationResult.Failed;

    /// <summary>
    /// Gives a reserved chord back to Windows. Does nothing when it is not reserved.
    /// </summary>
    /// <param name="chord">The chord.</param>
    public void Unreserve(Chord chord)
    {
        if (IsRunning)
        {
            Invoke(() => UnreserveOnThread(chord));
        }
    }

    /// <summary>
    /// Stops the listener thread, unregisters from Raw Input and gives back every reserved chord.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_state == StateNew)
            {
                Volatile.Write(ref _state, StateStopped);
                return;
            }
        }

        Stop();
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the listener thread and waits for it; runs it at once when
    /// called on that thread. Fails at once when the listener is not running.
    /// </summary>
    internal void Invoke(Action action) => Invoke(() =>
    {
        action();
        return true;
    });

    /// <summary>
    /// Runs <paramref name="function"/> on the listener thread and waits for its result; runs it at once
    /// when called on that thread. Fails at once when the listener is not running.
    /// </summary>
    /// <exception cref="InvalidOperationException">The listener is not running.</exception>
    internal T Invoke<T>(Func<T> function)
    {
        if (IsOnListenerThread)
        {
            return function();
        }

        // The work is posted to the listener thread itself, never to a window that may not exist yet:
        // PostMessage to a null window would post to the caller's own queue instead.
        if (!IsRunning)
        {
            throw new InvalidOperationException("The listener is not running.");
        }

        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Enqueue(() =>
        {
            try
            {
                done.SetResult(function());
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });

        if (!InputNativeMethods.PostThreadMessage(Volatile.Read(ref _nativeThreadId), WmAppWork, 0, 0))
        {
            throw new InvalidOperationException("The listener is not running.");
        }

        return done.Task.WaitAsync(CallTimeout).GetAwaiter().GetResult();
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint window, uint message, nint wParam, nint lParam)
    {
        if (message == InputNativeMethods.WmInputDeviceChange)
        {
            _current?.Raise(_current.DevicesChanged);
            return 0;
        }

        return InputNativeMethods.DefWindowProc(window, message, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    private static void OnWinEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time) =>
        _current?.Raise(_current.ForegroundChanged);

    private static uint ToHotkeyModifiers(HotkeyModifiers modifiers)
    {
        var result = InputNativeMethods.ModNoRepeat;
        if ((modifiers & HotkeyModifiers.Ctrl) != 0)
        {
            result |= InputNativeMethods.ModControl;
        }

        if ((modifiers & HotkeyModifiers.Alt) != 0)
        {
            result |= InputNativeMethods.ModAlt;
        }

        if ((modifiers & HotkeyModifiers.Shift) != 0)
        {
            result |= InputNativeMethods.ModShift;
        }

        if ((modifiers & HotkeyModifiers.Win) != 0)
        {
            result |= InputNativeMethods.ModWin;
        }

        return result;
    }

    private static InputNativeMethods.RAWINPUTDEVICE Device(ushort usage, uint flags, nint window) => new()
    {
        usUsagePage = InputNativeMethods.HidUsagePageGeneric,
        usUsage = usage,
        dwFlags = flags,
        hwndTarget = window,
    };

    private static void Register(InputNativeMethods.RAWINPUTDEVICE device)
    {
        if (!InputNativeMethods.RegisterRawInputDevices(&device, 1, (uint)sizeof(InputNativeMethods.RAWINPUTDEVICE)))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows refused the Raw Input registration.");
        }
    }

    private void Stop()
    {
        // The thread cleans up after itself when it leaves. Still starting, it sees the state and
        // leaves before its message loop; running, it is told to leave the loop. Called on the listener
        // thread itself (from a handler), this only asks it to leave once the handler returns.
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            if (_state is StateStarting or StateRunning)
            {
                if (_state == StateRunning)
                {
                    _ = InputNativeMethods.PostThreadMessage(_nativeThreadId, WmAppStop, 0, 0);
                }

                Volatile.Write(ref _state, StateStopping);
            }
        }

        if (thread is not null && thread != Thread.CurrentThread)
        {
            _ = thread.Join(CallTimeout);
        }
    }

    private void Run(TaskCompletionSource ready)
    {
        _current = this;
        Volatile.Write(ref _nativeThreadId, InputNativeMethods.GetCurrentThreadId());
        var className = $"SoundNation.RawInput.{Environment.ProcessId}.{Interlocked.Increment(ref _classCounter)}";
        var instance = InputNativeMethods.GetModuleHandle(null);
        var classRegistered = false;
        nint foregroundHook = 0;
        nint desktopHook = 0;
        try
        {
            fixed (char* name = className)
            {
                var windowClass = new InputNativeMethods.WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(InputNativeMethods.WNDCLASSEXW),
                    lpfnWndProc = &WindowProc,
                    hInstance = instance,
                    lpszClassName = name,
                };
                if (InputNativeMethods.RegisterClassEx(&windowClass) == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows refused the listener's window class.");
                }

                classRegistered = true;
                _window = InputNativeMethods.CreateWindowEx(0, name, null, 0, 0, 0, 0, 0, InputNativeMethods.HwndMessage, 0, instance, 0);
                if (_window == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows refused the listener's message-only window.");
                }
            }

            // Input sink: deliver input even though this window is never in the foreground.
            Register(Device(InputNativeMethods.HidUsageGenericKeyboard, InputNativeMethods.RidevInputSink | InputNativeMethods.RidevDevNotify, _window));

            foregroundHook = InputNativeMethods.SetWinEventHook(
                InputNativeMethods.EventSystemForeground, InputNativeMethods.EventSystemForeground, 0, &OnWinEvent, 0, 0, InputNativeMethods.WinEventOutOfContext);
            desktopHook = InputNativeMethods.SetWinEventHook(
                InputNativeMethods.EventSystemDesktopSwitch, InputNativeMethods.EventSystemDesktopSwitch, 0, &OnWinEvent, 0, 0, InputNativeMethods.WinEventOutOfContext);

            // This thread has its message queue now, so other threads can post calls to it.
            lock (_gate)
            {
                if (_state != StateStarting)
                {
                    throw new InvalidOperationException("The listener was disposed while it was starting.");
                }

                Volatile.Write(ref _state, StateRunning);
            }

            // After the change to Running, so a mouse setting made during the start is not missed.
            UpdateMouseRegistration();
            ready.SetResult();
            Pump();
        }
        catch (Exception exception) when (!ready.Task.IsCompleted)
        {
            ready.SetException(exception);
        }
        finally
        {
            CleanUp(className, instance, classRegistered, foregroundHook, desktopHook);
        }
    }

    private void Pump()
    {
        InputNativeMethods.MSG message;
        while (InputNativeMethods.GetMessage(&message, 0, 0, 0) > 0)
        {
            switch (message.message)
            {
                case InputNativeMethods.WmInput:
                    HandleRawInput(&message);
                    break;
                case InputNativeMethods.WmHotkey:
                    // Windows puts WM_HOTKEY ahead of the messages already queued, which can include the
                    // modifier presses of the same chord. Handle those first.
                    HandleRawInputUpTo(message.time);
                    OnReservedHotkey((int)message.wParam, message.lParam);
                    break;
                case WmAppWork:
                    RunWork();
                    break;
                case WmAppStop:
                    return;
                default:
                    _ = InputNativeMethods.DispatchMessage(&message);
                    break;
            }
        }
    }

    private void HandleRawInput(InputNativeMethods.MSG* message)
    {
        OnRawInput(message->lParam);

        // The system frees the input's memory here when the input arrived as RIM_INPUT.
        _ = InputNativeMethods.DefWindowProc(message->hwnd, message->message, message->wParam, message->lParam);
    }

    private void HandleRawInputUpTo(uint time)
    {
        InputNativeMethods.MSG pending;
        while (InputNativeMethods.PeekMessage(&pending, 0, InputNativeMethods.WmInput, InputNativeMethods.WmInput, InputNativeMethods.PmNoRemove)
            && unchecked((int)(pending.time - time)) <= 0
            && InputNativeMethods.PeekMessage(&pending, 0, InputNativeMethods.WmInput, InputNativeMethods.WmInput, InputNativeMethods.PmRemove))
        {
            HandleRawInput(&pending);
        }
    }

    [SkipLocalsInit]
    private void OnRawInput(nint rawInput)
    {
        var timestamp = Stopwatch.GetTimestamp();
        var buffer = stackalloc byte[RawInputBufferSize];
        var size = (uint)RawInputBufferSize;
        var headerSize = (uint)RawInputParser.HeaderSize(sizeof(nint));
        var read = InputNativeMethods.GetRawInputData(rawInput, InputNativeMethods.RidInput, buffer, &size, headerSize);
        if (read == 0 || read == uint.MaxValue)
        {
            return;
        }

        Span<RawInputEvent> events = stackalloc RawInputEvent[RawInputParser.MaxEventsPerMessage];
        var count = RawInputParser.Parse(new ReadOnlySpan<byte>(buffer, (int)read), sizeof(nint), timestamp, MapVirtualKey, events, out var deviceType);
        if (deviceType == RawInputParser.TypeMouse)
        {
            _mouseMessages++;
            _mouseButtonEvents += count;
        }
        else if (deviceType == RawInputParser.TypeKeyboard)
        {
            _keyboardMessages++;
            if (count == 0)
            {
                _ignoredKeyboardMessages++;
            }
        }

        var handler = InputReceived;
        if (handler is null)
        {
            return;
        }

        for (var index = 0; index < count; index++)
        {
            try
            {
                handler(in events[index]);
            }
            catch (Exception exception)
            {
                _handlerFailures++;
                LastHandlerFailure = exception;
            }
        }
    }

    private void OnReservedHotkey(int id, nint lParam)
    {
        // Windows swallows the key press of a reserved chord before Raw Input sees it; only the
        // release arrives as Raw Input. The press is raised from WM_HOTKEY instead.
        _reservedHotkeyMessages++;
        var handler = InputReceived;
        if (handler is null || !_reservedChords.TryGetValue(id, out var chord))
        {
            return;
        }

        var virtualKey = (ushort)((lParam >> 16) & 0xFFFF);
        var input = new RawInputEvent(InputEvent.ForKey(chord.Key, isDown: true, Stopwatch.GetTimestamp(), virtualKey), device: 0, extraInformation: 0, reservedChord: chord);
        try
        {
            handler(in input);
        }
        catch (Exception exception)
        {
            _handlerFailures++;
            LastHandlerFailure = exception;
        }
    }

    private void Raise(EventHandler? handler)
    {
        try
        {
            handler?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            // Called from Windows callbacks, where an exception would end the process.
            _handlerFailures++;
            LastHandlerFailure = exception;
        }
    }

    private void RunWork()
    {
        while (_work.TryDequeue(out var work))
        {
            work();
        }
    }

    private void UpdateMouseRegistration()
    {
        var wanted = ListenToMouse;
        if (wanted == _mouseRegistered)
        {
            return;
        }

        // RIDEV_REMOVE requires a null target window.
        Register(wanted
            ? Device(InputNativeMethods.HidUsageGenericMouse, InputNativeMethods.RidevInputSink | InputNativeMethods.RidevDevNotify, _window)
            : Device(InputNativeMethods.HidUsageGenericMouse, InputNativeMethods.RidevRemove, 0));
        _mouseRegistered = wanted;
    }

    private HotkeyReservationResult ReserveOnThread(Chord chord)
    {
        if (_reservations.ContainsKey(chord))
        {
            return HotkeyReservationResult.Reserved;
        }

        // Windows reports the press only by virtual key, so the key must be the only one with it.
        var virtualKey = chord.IsMouse ? 0 : VirtualKeyMap.ToReservableVirtualKey(chord.Key);
        if (virtualKey == 0)
        {
            return HotkeyReservationResult.NotSupported;
        }

        var id = _nextReservationId++;
        if (!InputNativeMethods.RegisterHotKey(_window, id, ToHotkeyModifiers(chord.Modifiers), virtualKey))
        {
            return Marshal.GetLastPInvokeError() == InputNativeMethods.ErrorHotkeyAlreadyRegistered
                ? HotkeyReservationResult.InUse
                : HotkeyReservationResult.Failed;
        }

        _reservations.Add(chord, id);
        _reservedChords.Add(id, chord);
        return HotkeyReservationResult.Reserved;
    }

    private void UnreserveOnThread(Chord chord)
    {
        if (_reservations.Remove(chord, out var id))
        {
            _reservedChords.Remove(id);
            _ = InputNativeMethods.UnregisterHotKey(_window, id);
        }
    }

    private void CleanUp(string className, nint instance, bool classRegistered, nint foregroundHook, nint desktopHook)
    {
        if (foregroundHook != 0)
        {
            _ = InputNativeMethods.UnhookWinEvent(foregroundHook);
        }

        if (desktopHook != 0)
        {
            _ = InputNativeMethods.UnhookWinEvent(desktopHook);
        }

        foreach (var id in _reservations.Values)
        {
            _ = InputNativeMethods.UnregisterHotKey(_window, id);
        }

        _reservations.Clear();
        _reservedChords.Clear();

        if (_window != 0)
        {
            // Removal fails harmlessly for a device type that was not registered.
            var keyboard = Device(InputNativeMethods.HidUsageGenericKeyboard, InputNativeMethods.RidevRemove, 0);
            _ = InputNativeMethods.RegisterRawInputDevices(&keyboard, 1, (uint)sizeof(InputNativeMethods.RAWINPUTDEVICE));
            if (_mouseRegistered)
            {
                var mouse = Device(InputNativeMethods.HidUsageGenericMouse, InputNativeMethods.RidevRemove, 0);
                _ = InputNativeMethods.RegisterRawInputDevices(&mouse, 1, (uint)sizeof(InputNativeMethods.RAWINPUTDEVICE));
                _mouseRegistered = false;
            }

            _ = InputNativeMethods.DestroyWindow(_window);
        }

        if (classRegistered)
        {
            fixed (char* name = className)
            {
                _ = InputNativeMethods.UnregisterClass(name, instance);
            }
        }

        _current = null;
        lock (_gate)
        {
            Volatile.Write(ref _state, StateStopped);
        }

        Volatile.Write(ref _running, 0);

        // Callers waiting in Invoke get a result instead of a timeout.
        RunWork();
    }
}
