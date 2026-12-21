using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

public sealed class HotkeyMapTests
{
    private static HotkeyBinding Binding(string actionId, string chord, bool reserved = false) =>
        new(actionId, Chord.Parse(chord), reserved);

    private static HotkeyMap Bind(HotkeyMap map, string actionId, string chord)
    {
        Assert.True(map.TryBind(Binding(actionId, chord), out var result, out var conflict), conflict);
        return result;
    }

    [Fact]
    public void ABoundChordCanBeFoundBothWays()
    {
        var map = Bind(HotkeyMap.Empty, "sound.airhorn", "Ctrl+Alt+F9");

        Assert.True(map.TryGetActionId(Chord.Parse("Ctrl+Alt+F9"), out var actionId));
        Assert.Equal("sound.airhorn", actionId);
        Assert.True(map.TryGetBinding("sound.airhorn", out var binding));
        Assert.Equal(Chord.Parse("Ctrl+Alt+F9"), binding.Chord);
        Assert.Equal(1, map.Count);
    }

    [Fact]
    public void BindingAChordThatAnotherActionUsesFailsAndNamesTheOwner()
    {
        var map = Bind(HotkeyMap.Empty, "sound.airhorn", "Numpad5");

        var bound = map.TryBind(Binding("sound.drum", "numpad5"), out var result, out var conflict);

        Assert.False(bound);
        Assert.Equal("sound.airhorn", conflict);
        Assert.Same(map, result);
    }

    [Fact]
    public void RebindingAnActionReplacesItsChordInPlace()
    {
        var map = Bind(Bind(HotkeyMap.Empty, "a", "F9"), "b", "F10");

        map = Bind(map, "a", "F11");

        Assert.Equal(["a", "b"], map.Bindings.Select(binding => binding.ActionId));
        Assert.Equal(Chord.Parse("F11"), map.Bindings[0].Chord);
        Assert.Null(map.FindConflict(Chord.Parse("F9")));
    }

    [Fact]
    public void RebindingAnActionToItsOwnChordIsNotAConflict()
    {
        var map = Bind(HotkeyMap.Empty, "a", "F9");

        Assert.True(map.TryBind(Binding("a", "F9", reserved: true), out var result, out _));
        Assert.True(result.Bindings[0].Reserved);
    }

    [Fact]
    public void FindConflictCanIgnoreTheActionBeingEdited()
    {
        var map = Bind(HotkeyMap.Empty, "a", "F9");

        Assert.Equal("a", map.FindConflict(Chord.Parse("F9")));
        Assert.Null(map.FindConflict(Chord.Parse("F9"), ignoringActionId: "a"));
        Assert.Null(map.FindConflict(Chord.Parse("Ctrl+F9")));
    }

    [Fact]
    public void ChordsOnTheSameKeyWithDifferentModifiersDoNotConflict()
    {
        var map = Bind(Bind(Bind(HotkeyMap.Empty, "plain", "F9"), "ctrl", "Ctrl+F9"), "shift", "Shift+F9");

        Assert.Equal(3, map.Count);
    }

    [Fact]
    public void UnbindRemovesOnlyThatAction()
    {
        var map = Bind(Bind(HotkeyMap.Empty, "a", "F9"), "b", "F10");

        var result = map.Unbind("a");

        Assert.Equal(["b"], result.Bindings.Select(binding => binding.ActionId));
        Assert.Same(result, result.Unbind("missing"));
        Assert.Same(HotkeyMap.Empty, result.Unbind("b"));
    }

    [Fact]
    public void MapsAreImmutable()
    {
        var before = Bind(HotkeyMap.Empty, "a", "F9");

        _ = Bind(before, "b", "F10");
        _ = before.Unbind("a");

        Assert.Equal(["a"], before.Bindings.Select(binding => binding.ActionId));
    }

    [Fact]
    public void CreateKeepsTheFirstOfConflictingBindingsAndReportsTheRest()
    {
        var map = HotkeyMap.Create(
            [
                Binding("a", "F9"),
                Binding("b", "F9"),
                Binding("a", "F10"),
                Binding("c", "Mouse4"),
            ],
            out var conflicts);

        Assert.Equal(["a", "c"], map.Bindings.Select(binding => binding.ActionId));
        Assert.Equal(2, conflicts.Count);
        Assert.Equal("b", conflicts[0].Binding.ActionId);
        Assert.Equal("a", conflicts[0].ExistingActionId);
        Assert.False(conflicts[0].IsDuplicateAction);
        Assert.True(conflicts[1].IsDuplicateAction);
    }

    [Fact]
    public void HasMouseChordsTellsWhetherTheMouseNeedsWatching()
    {
        var keyboard = Bind(HotkeyMap.Empty, "a", "F9");
        var mouse = Bind(keyboard, "b", "Mouse5");

        Assert.False(HotkeyMap.Empty.HasMouseChords);
        Assert.False(keyboard.HasMouseChords);
        Assert.True(mouse.HasMouseChords);
        Assert.False(mouse.Unbind("b").HasMouseChords);
    }

    [Fact]
    public void HasReservedChordsReflectsTheBindings()
    {
        var map = HotkeyMap.Create([Binding("a", "F9", reserved: true)], out _);

        Assert.True(map.HasReservedChords);
        Assert.False(map.Unbind("a").HasReservedChords);
    }

    [Fact]
    public void EmptyBindingsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => HotkeyMap.Empty.TryBind(default, out _, out _));
        Assert.Throws<ArgumentException>(() => HotkeyMap.Create([default], out _));
        Assert.Throws<ArgumentException>(() => new HotkeyBinding(" ", Chord.Parse("F9")));
        Assert.Throws<ArgumentException>(() => new HotkeyBinding("a", default));
    }

    [Theory]
    [InlineData("Mouse4")]
    [InlineData("RightCtrl")]
    public void OnlyKeyboardChordsWithANonModifierKeyCanBeReserved(string chord)
    {
        Assert.Throws<ArgumentException>(() => new HotkeyBinding("a", Chord.Parse(chord), reserved: true));
    }
}
