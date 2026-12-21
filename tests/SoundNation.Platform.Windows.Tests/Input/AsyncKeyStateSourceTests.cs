using SoundNation.Core.Hotkeys;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

// The virtual-key state is scripted: no real key state is read and no input is sent.
public sealed class AsyncKeyStateSourceTests
{
    private const int VirtualKeyUp = 0x26;
    private const int VirtualKeyNumpad8 = 0x68;
    private const int VirtualKeyF9 = 0x78;

    private readonly List<string> _fired = [];
    private readonly List<int> _queried = [];
    private readonly HotkeyMatcher _matcher = new();
    private long _time;

    public AsyncKeyStateSourceTests() =>
        _matcher.ActionTriggered += (in HotkeyActionEvent action) => _fired.Add((action.IsPressed ? "+" : "-") + action.ActionId);

    [Fact]
    public void ANewlyBoundKeypadKeyIsNotTakenForHeldWhileTheArrowThatSharesItsVirtualKeyIsDown()
    {
        // The Up arrow is down. With Num Lock off, Numpad 8 is VK_UP too, so the plain question
        // cannot tell the two keys apart.
        var keyState = SourceWithDown(VirtualKeyUp);
        Assert.True(keyState.IsKeyDown(KeyId.Parse("Numpad8")));
        _queried.Clear();

        _matcher.SetMap(MapOf(("numpad", "Numpad8")), keyState);
        Play("Numpad8+ Numpad8-");

        Assert.Equal(["+numpad", "-numpad"], _fired);

        // Only the virtual key that is Numpad 8's own was asked about, not VK_UP.
        Assert.Equal([VirtualKeyNumpad8], _queried);
    }

    [Fact]
    public void ANewlyBoundFunctionKeyThatIsHeldDoesNotFireOnItsAutoRepeat()
    {
        var keyState = SourceWithDown(VirtualKeyF9);

        _matcher.SetMap(MapOf(("new", "F9")), keyState);
        Play("F9+ F9+ F9+");

        Assert.Empty(_fired);
        Assert.Equal([VirtualKeyF9], _queried);

        Play("F9- F9+ F9-");

        Assert.Equal(["+new", "-new"], _fired);
    }

    [Fact]
    public void ANewMapDoesNotAskAboutKeysWhoseVirtualKeyIsSharedOrDependsOnTheLayout()
    {
        var keyState = SourceWithDown(VirtualKeyUp);

        _matcher.SetMap(MapOf(("enter", "NumpadEnter"), ("home", "Home"), ("letter", "Q"), ("up", "Up")), keyState);

        Assert.Empty(_queried);
    }

    private static HotkeyMap MapOf(params (string ActionId, string Chord)[] bindings)
    {
        var map = HotkeyMap.Create(bindings.Select(binding => new HotkeyBinding(binding.ActionId, Chord.Parse(binding.Chord))), out var conflicts);
        Assert.Empty(conflicts);
        return map;
    }

    private AsyncKeyStateSource SourceWithDown(int downVirtualKey) => new(virtualKey =>
    {
        _queried.Add(virtualKey);
        return virtualKey == downVirtualKey;
    });

    // "F9+" is a key down, "F9-" a key up.
    private void Play(string sequence)
    {
        foreach (var step in sequence.Split(' '))
        {
            _time += 10;
            _matcher.Process(InputEvent.ForKey(KeyId.Parse(step[..^1]), isDown: step[^1] == '+', _time));
        }
    }
}
