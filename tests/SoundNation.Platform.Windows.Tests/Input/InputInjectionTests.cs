using System.Collections.Concurrent;
using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

/// <summary>
/// End-to-end tests that inject F13 to F24 with <c>SendInput</c> into a window of the test's own.
/// They take the foreground for a moment, so they run only when asked for:
/// set <c>SOUNDNATION_INPUT_TESTS=1</c> and run them while not typing.
/// </summary>
[Trait("Category", "Hardware")]
[Collection(RawInputTestGroup.Name)]
public sealed class InputInjectionTests : IDisposable
{
    private const string OptInVariable = "SOUNDNATION_INPUT_TESTS";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private readonly ConcurrentQueue<string> _actions = new();
    private readonly SemaphoreSlim _actionSignal = new(0);
    private readonly GlobalHotkeys _hotkeys = new();
    private readonly FunctionKeyInjector _keys = new();
    private ForegroundTestWindow? _window;
    private int _rawEvents;

    public InputInjectionTests()
    {
        _hotkeys.ActionTriggered += OnAction;
        _hotkeys.Listener.InputReceived += OnRawInput;
    }

    public void Dispose()
    {
        _keys.Dispose();
        _hotkeys.Dispose();
        _window?.Dispose();
        _actionSignal.Dispose();
    }

    [Fact]
    public void AnInjectedKeyFiresItsActionAndStillReachesTheAppInFront()
    {
        StartInFront(new HotkeyBinding("sound.f13", Chord.Parse("F13")));

        _keys.Send(13, down: true);
        Assert.Equal("+sound.f13", NextAction());
        _keys.Send(13, down: false);
        Assert.Equal("-sound.f13", NextAction());

        Assert.True(SpinWait.SpinUntil(() => _window!.FunctionKeyPresses == 1, Patience));
    }

    [Fact]
    public void AReservedChordFiresButNoLongerReachesTheAppInFront()
    {
        StartInFront(new HotkeyBinding("sound.f14", Chord.Parse("F14"), reserved: true));
        var reservation = Assert.Single(_hotkeys.Reservations);
        Assert.SkipWhen(reservation.Result == HotkeyReservationResult.InUse, "Another program holds F14.");
        Assert.Equal(HotkeyReservationResult.Reserved, reservation.Result);

        _keys.Tap(14);

        Assert.Equal("+sound.f14", NextAction());
        Assert.Equal("-sound.f14", NextAction());

        // Each reserved press counts as a new press, so Raw Input must not see it a second time.
        Assert.False(_actionSignal.Wait(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken), "The press also arrived through Raw Input.");
        Assert.Equal(0, _window!.FunctionKeyPresses);
        Assert.Equal(1, _hotkeys.Listener.Statistics.ReservedHotkeyMessages);
    }

    [Fact]
    public void ABurstOfThirtyKeysASecondLosesNoRelease()
    {
        const int Presses = 30;
        StartInFront(new HotkeyBinding("sound.f16", Chord.Parse("F16")));

        for (var press = 0; press < Presses; press++)
        {
            _keys.Send(16, down: true);
            Thread.Sleep(16);
            _keys.Send(16, down: false);
            Thread.Sleep(17);
        }

        for (var press = 0; press < Presses; press++)
        {
            Assert.Equal("+sound.f16", NextAction());
            Assert.Equal("-sound.f16", NextAction());
        }

        Assert.Equal(0, _hotkeys.Listener.Statistics.HandlerFailures);
    }

    [Fact]
    public void AHeldKeyRepeatsWithoutRetriggeringAndSurvivesAResync()
    {
        StartInFront(new HotkeyBinding("sound.f18", Chord.Parse("F18")));

        _keys.Send(18, down: true);
        Assert.Equal("+sound.f18", NextAction());
        for (var repeat = 0; repeat < 5; repeat++)
        {
            _keys.Send(18, down: true);
        }

        _hotkeys.Resync();
        Assert.False(_actionSignal.Wait(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken), "A repeat or the resync changed the held action.");

        _keys.Send(18, down: false);
        Assert.Equal("-sound.f18", NextAction());
    }

    [Fact]
    public void UnboundKeysReachTheListenerButFireNothing()
    {
        StartInFront(new HotkeyBinding("sound.f13", Chord.Parse("F13")));
        var before = Volatile.Read(ref _rawEvents);

        _keys.Tap(21);
        _keys.Tap(22);

        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _rawEvents) - before == 4, Patience));
        Assert.False(_actionSignal.Wait(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));
    }

    private void StartInFront(params HotkeyBinding[] bindings)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(OptInVariable) == "1", $"Set {OptInVariable}=1 to run the input injection tests.");

        _window = new ForegroundTestWindow();
        Assert.SkipUnless(_window.Handle != 0 && _window.TryTakeForeground(), "Windows did not give the test window the foreground.");

        var map = HotkeyMap.Create(bindings, out var conflicts);
        Assert.Empty(conflicts);
        _hotkeys.SetMap(map);
        _hotkeys.Start();
    }

    private string NextAction()
    {
        Assert.True(_actionSignal.Wait(Patience, TestContext.Current.CancellationToken), "No action arrived.");
        Assert.True(_actions.TryDequeue(out var action));
        return action;
    }

    private void OnAction(in HotkeyActionEvent action)
    {
        _actions.Enqueue((action.IsPressed ? "+" : "-") + action.ActionId);
        _actionSignal.Release();
    }

    private void OnRawInput(in RawInputEvent input) => Interlocked.Increment(ref _rawEvents);
}
