using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

// Needs an interactive desktop session; sends no input.
[Trait("Category", "Hardware")]
[Collection(RawInputTestGroup.Name)]
public sealed class RawInputListenerTests
{
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const int CompetingHotkeyId = 0x5A5A;

    // Chords nobody presses by accident: F-keys above F12 with three modifiers.
    private static readonly Chord RareChord = Chord.Parse("Ctrl+Alt+Shift+F20");
    private const uint RareChordModifiers = TestNativeMethods.ModControl | TestNativeMethods.ModAlt | TestNativeMethods.ModShift | TestNativeMethods.ModNoRepeat;
    private const uint VirtualKeyF20 = 0x83;

    [Fact]
    public void TheListenerStartsAndStops()
    {
        var listener = new RawInputListener();
        Assert.False(listener.IsRunning);
        Assert.Equal(0, listener.NativeThreadId);

        listener.Start();
        Assert.True(listener.IsRunning);
        Assert.NotEqual(0, listener.NativeThreadId);

        listener.Dispose();
        Assert.False(listener.IsRunning);
        listener.Dispose();
    }

    [Fact]
    public void AListenerStartsOnlyOnce()
    {
        using var listener = new RawInputListener();
        listener.Start();
        listener.Dispose();

        Assert.Throws<InvalidOperationException>(listener.Start);
    }

    [Fact]
    public void ADisposedListenerThatNeverRanCannotStart()
    {
        var listener = new RawInputListener();
        listener.Dispose();

        Assert.Throws<InvalidOperationException>(listener.Start);
    }

    [Fact]
    public void OnlyOneListenerRunsInAProcess()
    {
        using (var first = new RawInputListener())
        {
            first.Start();
            using var second = new RawInputListener();

            Assert.Throws<InvalidOperationException>(second.Start);
            Assert.True(first.IsRunning);
        }

        using var next = new RawInputListener();
        next.Start();
        Assert.True(next.IsRunning);
    }

    [Fact]
    public void ACallToAListenerThatIsNotRunningFailsAtOnceAndPostsNothing()
    {
        // Before the fix, the call went to a window that did not exist yet, so Windows posted it to the
        // caller's own queue, and the caller waited five seconds for a TimeoutException.
        var listener = new RawInputListener();
        var watch = Stopwatch.StartNew();
        Assert.Throws<InvalidOperationException>(() => listener.Invoke(() => 1));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The call took {watch.Elapsed}.");
        Assert.False(TestNativeMethods.PeekMessageW(out _, 0, TestNativeMethods.WmApp, TestNativeMethods.WmApp + 0xFF, TestNativeMethods.PmRemove));

        listener.Start();
        Assert.Equal(1, listener.Invoke(() => 1));
        listener.Dispose();

        Assert.Throws<InvalidOperationException>(() => listener.Invoke(() => 1));
        Assert.False(TestNativeMethods.PeekMessageW(out _, 0, TestNativeMethods.WmApp, TestNativeMethods.WmApp + 0xFF, TestNativeMethods.PmRemove));
    }

    [Fact]
    public void DisposingWhileTheListenerStartsNeverLeavesItRunning()
    {
        for (var round = 0; round < 40; round++)
        {
            var listener = new RawInputListener();
            using var go = new Barrier(2);
            Exception? failure = null;
            var starter = new Thread(() =>
            {
                go.SignalAndWait();
                try
                {
                    listener.Start();
                }
                catch (InvalidOperationException)
                {
                    // Disposed before or while it started.
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            starter.Start();

            go.SignalAndWait(TestContext.Current.CancellationToken);
            Thread.SpinWait(round * 2000);
            listener.Dispose();
            Assert.True(starter.Join(TimeSpan.FromSeconds(10)));
            Assert.Null(failure);
            listener.Dispose();

            Assert.False(listener.IsRunning);

            // Throws if the first listener was left running.
            using var next = new RawInputListener();
            next.Start();
        }
    }

    [Fact]
    public void TheKeyboardIsRegisteredAsAnInputSinkAndTheMouseOnlyOnRequest()
    {
        using (var listener = new RawInputListener())
        {
            listener.Start();
            var keyboard = Assert.Single(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericKeyboard);
            Assert.Equal(TestNativeMethods.HidUsagePageGeneric, keyboard.usUsagePage);
            Assert.NotEqual(0u, keyboard.dwFlags & TestNativeMethods.RidevInputSink);
            Assert.NotEqual(0, keyboard.hwndTarget);
            Assert.DoesNotContain(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);

            listener.ListenToMouse = true;
            var mouse = Assert.Single(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);
            Assert.NotEqual(0u, mouse.dwFlags & TestNativeMethods.RidevInputSink);

            listener.ListenToMouse = false;
            Assert.DoesNotContain(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);

            listener.ListenToMouse = true;
        }

        Assert.Empty(Registered());
    }

    [Fact]
    public void DeviceNotificationsArrive()
    {
        // With RIDEV_DEVNOTIFY, Windows reports every keyboard already connected right after registering.
        using var listener = new RawInputListener();
        using var notified = new ManualResetEventSlim();
        listener.DevicesChanged += (_, _) => notified.Set();

        listener.Start();

        Assert.True(notified.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void MouseListeningChosenBeforeStartApplies()
    {
        using var listener = new RawInputListener { ListenToMouse = true };
        listener.Start();

        Assert.Contains(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);
    }

    [Fact]
    public void AChordIsReservedUntilItIsGivenBack()
    {
        using var listener = new RawInputListener();
        listener.Start();

        Assert.Equal(HotkeyReservationResult.Reserved, listener.Reserve(RareChord));
        Assert.Equal(HotkeyReservationResult.Reserved, listener.Reserve(RareChord));
        Assert.False(TestNativeMethods.RegisterHotKey(0, CompetingHotkeyId, RareChordModifiers, VirtualKeyF20));
        Assert.Equal(ErrorHotkeyAlreadyRegistered, Marshal.GetLastPInvokeError());

        listener.Unreserve(RareChord);
        AssertFreeForOthers();
    }

    [Fact]
    public void AChordAnotherProgramHoldsIsInUse()
    {
        Assert.True(TestNativeMethods.RegisterHotKey(0, CompetingHotkeyId, RareChordModifiers, VirtualKeyF20));
        try
        {
            using var listener = new RawInputListener();
            listener.Start();

            Assert.Equal(HotkeyReservationResult.InUse, listener.Reserve(RareChord));
        }
        finally
        {
            Assert.True(TestNativeMethods.UnregisterHotKey(0, CompetingHotkeyId));
        }
    }

    [Fact]
    public void StoppingGivesBackEveryReservedChord()
    {
        var listener = new RawInputListener();
        listener.Start();
        Assert.Equal(HotkeyReservationResult.Reserved, listener.Reserve(RareChord));

        listener.Dispose();

        AssertFreeForOthers();
    }

    // Reserving NumpadEnter would also swallow Enter, and Home would also swallow Numpad 7; a letter
    // swallows whichever key types it in the layout in front.
    [Theory]
    [InlineData("Mouse4")]
    [InlineData("Ctrl+Mouse1")]
    [InlineData("RightCtrl")]
    [InlineData("Ctrl+LeftShift")]
    [InlineData("NumpadEnter")]
    [InlineData("Home")]
    [InlineData("Ctrl+Alt+Shift+Q")]
    public void MouseModifierAndSharedKeyChordsAreNotReserved(string chord)
    {
        using var listener = new RawInputListener();
        listener.Start();

        Assert.Equal(HotkeyReservationResult.NotSupported, listener.Reserve(Chord.Parse(chord)));
    }

    [Fact]
    public void ReservingNeedsARunningListener()
    {
        using var listener = new RawInputListener();

        Assert.Equal(HotkeyReservationResult.Failed, listener.Reserve(RareChord));
        listener.Unreserve(RareChord);
    }

    [Fact]
    public void GlobalHotkeysWatchTheMouseOnlyWhileAMouseChordIsBound()
    {
        using var hotkeys = new GlobalHotkeys();
        hotkeys.Start();
        Assert.False(hotkeys.Listener.ListenToMouse);
        Assert.DoesNotContain(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);

        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.airhorn", Chord.Parse("Mouse4"))));
        Assert.True(hotkeys.Listener.ListenToMouse);
        Assert.Contains(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);

        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.airhorn", Chord.Parse("Ctrl+Alt+F9"))));
        Assert.False(hotkeys.Listener.ListenToMouse);
        Assert.DoesNotContain(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);
    }

    [Fact]
    public void GlobalHotkeysKeepWatchingTheMouseUntilAHeldButtonIsReleased()
    {
        var keyState = new ScriptedKeyState { HeldButton = HotkeyMouseButton.X1 };
        using var hotkeys = new GlobalHotkeys(keyState);
        hotkeys.Start();

        // Mouse4 is down while a map binds it and the next map no longer does.
        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.airhorn", Chord.Parse("Mouse4"))));
        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.airhorn", Chord.Parse("Ctrl+Alt+F9"))));
        Assert.True(hotkeys.Listener.ListenToMouse);
        Assert.Contains(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);

        // Once the button is up (here found by a resync; a real release does the same), the mouse is let go.
        keyState.HeldButton = HotkeyMouseButton.None;
        hotkeys.Resync();
        Assert.False(hotkeys.Listener.ListenToMouse);
        Assert.DoesNotContain(Registered(), device => device.usUsage == TestNativeMethods.HidUsageGenericMouse);
    }

    [Fact]
    public void GlobalHotkeysReserveTheBindingsThatAskAndReportTheOutcome()
    {
        using var hotkeys = new GlobalHotkeys();
        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.rare", RareChord, reserved: true)));
        Assert.Empty(hotkeys.Reservations);

        hotkeys.Start();
        var reservation = Assert.Single(hotkeys.Reservations);
        Assert.Equal(new HotkeyReservation("sound.rare", RareChord, HotkeyReservationResult.Reserved), reservation);

        var results = hotkeys.SetMap(MapOf(new HotkeyBinding("sound.rare", RareChord, reserved: false)));
        Assert.Empty(results);
        AssertFreeForOthers();

        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.rare", RareChord, reserved: true)));
        hotkeys.Dispose();
        AssertFreeForOthers();
    }

    [Fact]
    public void EveryReservedPressFiresEvenWhenRawInputSawNeitherTheModifiersNorTheRelease()
    {
        using var hotkeys = new GlobalHotkeys();
        var actions = new ConcurrentQueue<string>();
        hotkeys.ActionTriggered += (in HotkeyActionEvent action) => actions.Enqueue((action.IsPressed ? "+" : "-") + action.ActionId);
        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.rare", RareChord, reserved: true)));
        hotkeys.Start();
        Assert.Equal(HotkeyReservationResult.Reserved, Assert.Single(hotkeys.Reservations).Result);

        // The message Windows posts for each press of the chord, also while it keeps every key from
        // Raw Input (an administrator window in front). A listener's first reservation has ID 1.
        var lParam = (nint)((VirtualKeyF20 << 16) | (RareChordModifiers & 0x000F));
        var thread = (uint)hotkeys.Listener.NativeThreadId;
        Assert.True(TestNativeMethods.PostThreadMessageW(thread, TestNativeMethods.WmHotkey, 1, lParam));
        Assert.True(TestNativeMethods.PostThreadMessageW(thread, TestNativeMethods.WmHotkey, 1, lParam));

        Assert.True(SpinWait.SpinUntil(() => actions.Count >= 3, TimeSpan.FromSeconds(2)));
        Assert.Equal(["+sound.rare", "-sound.rare", "+sound.rare"], actions);
        Assert.Equal(2, hotkeys.Listener.Statistics.ReservedHotkeyMessages);
    }

    [Fact]
    public void ResyncAndReleaseAllAreSafeWithNothingHeld()
    {
        using var hotkeys = new GlobalHotkeys();
        hotkeys.Resync();
        hotkeys.ReleaseAll();

        hotkeys.Start();
        hotkeys.SetMap(MapOf(new HotkeyBinding("sound.airhorn", Chord.Parse("F13"))));
        hotkeys.Resync();
        hotkeys.ReleaseAll();

        Assert.Equal(0, hotkeys.Listener.Statistics.HandlerFailures);
    }

    private static HotkeyMap MapOf(params HotkeyBinding[] bindings)
    {
        var map = HotkeyMap.Create(bindings, out var conflicts);
        Assert.Empty(conflicts);
        return map;
    }

    private static void AssertFreeForOthers()
    {
        Assert.True(TestNativeMethods.RegisterHotKey(0, CompetingHotkeyId, RareChordModifiers, VirtualKeyF20));
        Assert.True(TestNativeMethods.UnregisterHotKey(0, CompetingHotkeyId));
    }

    private static TestNativeMethods.RAWINPUTDEVICE[] Registered()
    {
        var size = (uint)Marshal.SizeOf<TestNativeMethods.RAWINPUTDEVICE>();
        uint count = 0;
        _ = TestNativeMethods.GetRegisteredRawInputDevices(null, ref count, size);
        var devices = new TestNativeMethods.RAWINPUTDEVICE[count];
        if (count > 0)
        {
            var read = TestNativeMethods.GetRegisteredRawInputDevices(devices, ref count, size);
            Assert.Equal(count, read);
        }

        return devices;
    }
}
