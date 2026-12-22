using SoundNation.Core.Hotkeys;

namespace SoundNation.Core.Tests.Hotkeys;

public sealed class HotkeyMatcherTests
{
    [Fact]
    public void ASingleKeyPressesOnDownAndReleasesOnUp()
    {
        var script = new MatcherScript(("a", "F9")).Play("F9+");

        Assert.Equal(["+a"], script.Fired);
        Assert.Equal(1, script.Matcher.PressedCount);

        script.Play("F9-");

        Assert.Equal(["+a", "-a"], script.Fired);
        Assert.Equal(0, script.Matcher.PressedCount);
    }

    [Fact]
    public void TheEventCarriesTheTimestampOfTheInputThatCausedIt()
    {
        var script = new MatcherScript(("a", "F9")).Play("F9+ F9-");

        Assert.Equal([10L, 20L], script.Timestamps);
    }

    [Fact]
    public void AKeyThatIsHeldWhileItIsChosenDoesNotPressUntilItWasLetGo()
    {
        var script = new MatcherScript();
        script.Matcher.TracksUnbound = true;
        script.Play("A+");
        script.Matcher.TracksUnbound = false;

        // Whether a letter is down cannot be asked, so the matcher has to know.
        script.Matcher.SetMap(MatcherScript.MapOf(("a", "A")), new ScriptedKeyState().HoldShared("A"));
        script.Play("A+ A+");
        Assert.Empty(script.Fired);

        script.Play("A- A+");
        Assert.Equal(["+a"], script.Fired);
    }

    [Fact]
    public void ModifiersMayGoDownInAnyOrder()
    {
        var script = new MatcherScript(("a", "Ctrl+Alt+F9"));

        script.Play("Ctrl+ Alt+ F9+ F9- Alt- Ctrl-");
        script.Play("Alt+ Ctrl+ F9+ F9- Ctrl- Alt-");

        Assert.Equal(["+a", "-a", "+a", "-a"], script.Fired);
    }

    [Fact]
    public void EitherCtrlKeySatisfiesCtrl()
    {
        var script = new MatcherScript(("a", "Ctrl+F9"));

        script.Play("RightCtrl+ F9+ F9- RightCtrl-");

        Assert.Equal(["+a", "-a"], script.Fired);
    }

    [Fact]
    public void ReleasingOneOfTwoHeldCtrlKeysKeepsCtrlHeld()
    {
        var script = new MatcherScript(("a", "Ctrl+F9"));

        script.Play("LeftCtrl+ RightCtrl+ LeftCtrl- F9+ F9- RightCtrl-");

        Assert.Equal(["+a", "-a"], script.Fired);
    }

    [Fact]
    public void AutoRepeatDoesNotPressAgain()
    {
        var script = new MatcherScript(("a", "Ctrl+F9"));

        script.Play("Ctrl+ Ctrl+ Ctrl+ F9+ F9+ F9+ F9+ F9+ F9- Ctrl+ Ctrl-");

        Assert.Equal(["+a", "-a"], script.Fired);
    }

    [Fact]
    public void HoldToPlaySeesOnePressAndOneReleaseHoweverLongTheKeyIsHeld()
    {
        var script = new MatcherScript(("hold", "Numpad5"));

        script.Play("Numpad5+");
        for (var repeat = 0; repeat < 1000; repeat++)
        {
            script.Play("Numpad5+");
        }

        script.Play("Numpad5-");

        Assert.Equal(["+hold", "-hold"], script.Fired);
        Assert.Equal(10010L, script.Timestamps[1] - script.Timestamps[0]);
    }

    [Fact]
    public void LettingGoOfTheModifierFirstKeepsTheActionPressedUntilTheKeyIsReleased()
    {
        var script = new MatcherScript(("a", "Ctrl+F9")).Play("Ctrl+ F9+ Ctrl-");

        Assert.Equal(["+a"], script.Fired);

        script.Play("F9+ F9-");

        Assert.Equal(["+a", "-a"], script.Fired);
    }

    [Fact]
    public void AModifierPressedAfterTheKeyDoesNotCount()
    {
        var script = new MatcherScript(("a", "Ctrl+F9"));

        script.Play("F9+ Ctrl+ F9- Ctrl-");

        Assert.Empty(script.Fired);
    }

    [Fact]
    public void ExtraHeldModifiersDoNotBlockAChord()
    {
        var script = new MatcherScript(("a", "Numpad5"));

        script.Play("Shift+ Numpad5+ Numpad5- Shift-");

        Assert.Equal(["+a", "-a"], script.Fired);
    }

    [Fact]
    public void TheChordWithTheMostHeldModifiersWins()
    {
        var script = new MatcherScript(("plain", "F9"), ("ctrl", "Ctrl+F9"), ("ctrl-shift", "Ctrl+Shift+F9"));

        script.Play("F9+ F9-");
        script.Play("Ctrl+ F9+ F9- Ctrl-");
        script.Play("Ctrl+ Shift+ F9+ F9- Shift- Ctrl-");
        script.Play("Ctrl+ Shift+ Alt+ F9+ F9- Alt- Shift- Ctrl-");
        script.Play("Alt+ F9+ F9- Alt-");

        Assert.Equal(["+plain", "-plain", "+ctrl", "-ctrl", "+ctrl-shift", "-ctrl-shift", "+ctrl-shift", "-ctrl-shift", "+plain", "-plain"], script.Fired);
    }

    [Fact]
    public void ATieBetweenEquallySpecificChordsIsDecidedByModifierOrder()
    {
        var script = new MatcherScript(("alt", "Alt+F9"), ("ctrl", "Ctrl+F9"));

        script.Play("Ctrl+ Alt+ F9+ F9- Alt- Ctrl-");

        Assert.Equal(["+ctrl", "-ctrl"], script.Fired);
    }

    [Fact]
    public void TwoHeldActionsReleaseInEitherOrder()
    {
        var script = new MatcherScript(("a", "F9"), ("b", "F10"));

        script.Play("F9+ F10+ F9- F10-");
        script.Play("F9+ F10+ F10- F9-");

        Assert.Equal(["+a", "+b", "-a", "-b", "+a", "+b", "-b", "-a"], script.Fired);
    }

    [Fact]
    public void ManyActionsCanBeHeldAtOnce()
    {
        var keys = Enumerable.Range(13, 12).Select(f => $"F{f}").ToArray();
        var script = new MatcherScript([.. keys.Select(key => (key, key))]);

        script.Play(string.Join(' ', keys.Select(key => key + "+")));
        Assert.Equal(12, script.Matcher.PressedCount);

        var reversed = Enumerable.Reverse(keys).ToArray();
        script.Play(string.Join(' ', reversed.Select(key => key + "-")));

        Assert.Equal(keys.Select(key => "+" + key).Concat(reversed.Select(key => "-" + key)), script.Fired);
    }

    [Fact]
    public void MouseButtonsWorkLikeKeys()
    {
        var script = new MatcherScript(("back", "Mouse4"), ("ctrl-forward", "Ctrl+Mouse5"));

        script.Play("Mouse4+ Mouse4- Ctrl+ Mouse5+ Ctrl- Mouse5- Mouse5+ Mouse5-");

        Assert.Equal(["+back", "-back", "+ctrl-forward", "-ctrl-forward"], script.Fired);
    }

    [Fact]
    public void AModifierKeyCanBeAChordOnItsOwn()
    {
        var script = new MatcherScript(("ptt", "RightCtrl"), ("a", "Ctrl+F9"));

        script.Play("RightCtrl+ RightCtrl+ F9+ F9- RightCtrl-");

        Assert.Equal(["+ptt", "+a", "-a", "-ptt"], script.Fired);
    }

    [Fact]
    public void AModifierKeyChordDoesNotCountItselfAsAHeldModifier()
    {
        var script = new MatcherScript(("ctrl-rctrl", "Ctrl+RightCtrl"));

        script.Play("RightCtrl+ RightCtrl-");
        Assert.Empty(script.Fired);

        script.Play("LeftCtrl+ RightCtrl+ RightCtrl- LeftCtrl-");
        Assert.Equal(["+ctrl-rctrl", "-ctrl-rctrl"], script.Fired);
    }

    [Fact]
    public void AReleaseWithoutAPressIsIgnored()
    {
        var script = new MatcherScript(("a", "F9"));

        script.Play("F9- Ctrl- Mouse4-");

        Assert.Empty(script.Fired);
    }

    [Fact]
    public void ANewMapAppliesToTheNextPressAndAHeldActionIsStillReleasedByItsKey()
    {
        var script = new MatcherScript(("old", "F9")).Play("F9+");

        script.Matcher.SetMap(MatcherScript.MapOf(("new", "F10")), new ScriptedKeyState().Hold("F9"));
        script.Play("F9- F9+ F9- F10+ F10-");

        Assert.Equal(["+old", "-old", "+new", "-new"], script.Fired);
    }

    [Fact]
    public void AKeyHeldWhileANewMapStartsBindingItDoesNotFireOnItsAutoRepeat()
    {
        // The "press a key" box applies the new map while the key just picked is still down.
        var script = new MatcherScript(("old", "F10"));

        script.Matcher.SetMap(MatcherScript.MapOf(("new", "F9"), ("back", "Mouse4")), new ScriptedKeyState().Hold("F9").Hold(HotkeyMouseButton.X1));
        script.Play("F9+ F9+ F9+ Mouse4-");

        Assert.Empty(script.Fired);

        script.Play("F9- F9+ F9- Mouse4+ Mouse4-");

        Assert.Equal(["+new", "-new", "+back", "-back"], script.Fired);
    }

    [Fact]
    public void AKeyWhoseStateMayBeAnotherKeysIsNotCountedAsHeldByANewMap()
    {
        // Like Numpad 8 while the Up arrow is down: only the plain question says it is held.
        var script = new MatcherScript(("old", "F10"));

        script.Matcher.SetMap(MatcherScript.MapOf(("new", "Numpad8")), new ScriptedKeyState().HoldShared("Numpad8"));

        Assert.Equal(0, script.Matcher.TrackedInputCount);

        script.Play("Numpad8+ Numpad8-");

        Assert.Equal(["+new", "-new"], script.Fired);
    }

    [Fact]
    public void ANewMapAsksOnlyAboutTheKeysItBindsThatAreNotTrackedYet()
    {
        var script = new MatcherScript(("a", "F9")).Play("F9+ A+ B+ Ctrl+");
        var state = new ScriptedKeyState().Hold("F9").Hold("A").Hold("LeftCtrl");

        // F9 is tracked already and RightCtrl is a modifier key: only F10 and Mouse4 are asked about.
        script.Matcher.SetMap(MatcherScript.MapOf(("a", "F9"), ("b", "Ctrl+F9"), ("c", "F10"), ("d", "Mouse4"), ("e", "RightCtrl")), state);

        Assert.Equal(2, state.Queries);
        Assert.Equal(2, script.Matcher.TrackedInputCount);
        Assert.Equal(["+a"], script.Fired);
    }

    [Fact]
    public void AMouseButtonHeldIsKnownUntilItsReleaseArrives()
    {
        var script = new MatcherScript(("back", "Mouse4"));
        Assert.False(script.Matcher.IsMouseButtonHeld);

        script.Play("Mouse4+");
        script.Matcher.SetMap(HotkeyMap.Empty, new ScriptedKeyState());

        Assert.True(script.Matcher.IsMouseButtonHeld);

        script.Play("Mouse4-");

        Assert.False(script.Matcher.IsMouseButtonHeld);
        Assert.Equal(["+back", "-back"], script.Fired);
    }

    [Fact]
    public void AReservedPressFiresWithoutTheModifiersRawInputMissed()
    {
        var script = new MatcherScript(("a", "Ctrl+Alt+F10"));

        script.PressReserved("Ctrl+Alt+F10").Play("F10+ F10+ F10-");

        Assert.Equal(["+a", "-a"], script.Fired);
        Assert.Equal(0, script.Matcher.TrackedInputCount);
    }

    [Fact]
    public void TwoReservedPressesWithNoReleaseBetweenThemPressReleaseAndPressAgain()
    {
        var script = new MatcherScript(("a", "F14"));

        script.PressReserved("F14").PressReserved("F14");

        Assert.Equal(["+a", "-a", "+a"], script.Fired);
        Assert.Equal(1, script.Matcher.PressedCount);

        script.Play("F14-");

        Assert.Equal(["+a", "-a", "+a", "-a"], script.Fired);
        Assert.Equal(0, script.Matcher.PressedCount);
    }

    [Fact]
    public void AReservedPressIsNotTakenForARepeatOfAKeyWhoseReleaseWasLost()
    {
        // F10 went down without Ctrl and Alt seen, and its release was lost.
        var script = new MatcherScript(("a", "Ctrl+Alt+F10")).Play("F10+");

        script.PressReserved("Ctrl+Alt+F10");

        Assert.Equal(["+a"], script.Fired);
    }

    [Fact]
    public void AReservedPressPressesExactlyItsOwnChord()
    {
        var script = new MatcherScript(("plain", "F10"), ("ctrl-alt", "Ctrl+Alt+F10")).Play("Ctrl+ Alt+ Shift+");

        script.PressReserved("Ctrl+Alt+F10").Play("F10-");
        script.PressReserved("F10").Play("F10-");

        Assert.Equal(["+ctrl-alt", "-ctrl-alt", "+plain", "-plain"], script.Fired);
    }

    [Fact]
    public void AReservedPressOfAChordNoLongerBoundDoesNothing()
    {
        var script = new MatcherScript(("a", "F10"));

        script.PressReserved("Ctrl+F10").PressReserved("F11").PressReserved("RightCtrl");

        Assert.Empty(script.Fired);
        Assert.Equal(0, script.Matcher.TrackedInputCount);
    }

    [Fact]
    public void ResyncReleasesAnActionWhoseKeyUpWasLost()
    {
        var script = new MatcherScript(("hold", "F9")).Play("F9+");

        script.Matcher.Resync(new ScriptedKeyState());

        Assert.Equal(["+hold", "-hold"], script.Fired);
        Assert.Equal(0, script.Matcher.PressedCount);

        // The key is no longer considered held, so its next press is a press, not a repeat.
        script.Play("F9+ F9-");
        Assert.Equal(["+hold", "-hold", "+hold", "-hold"], script.Fired);
    }

    [Fact]
    public void ResyncKeepsWhatIsStillHeld()
    {
        var script = new MatcherScript(("a", "F9"), ("b", "Mouse4")).Play("Ctrl+ F9+ Mouse4+");

        script.Matcher.Resync(new ScriptedKeyState().Hold("F9").Hold("LeftCtrl").Hold(HotkeyMouseButton.X1));

        Assert.Equal(["+a", "+b"], script.Fired);
        Assert.Equal(2, script.Matcher.PressedCount);
    }

    [Fact]
    public void ResyncForgetsAStuckModifier()
    {
        var script = new MatcherScript(("plain", "F9"), ("ctrl", "Ctrl+F9")).Play("Ctrl+");

        script.Matcher.Resync(new ScriptedKeyState());
        script.Play("F9+ F9-");

        Assert.Equal(["+plain", "-plain"], script.Fired);
    }

    [Fact]
    public void ResyncReleasesAStuckMouseButton()
    {
        var script = new MatcherScript(("b", "Mouse5")).Play("Mouse5+");

        script.Matcher.Resync(new ScriptedKeyState());

        Assert.Equal(["+b", "-b"], script.Fired);
    }

    [Fact]
    public void ResyncNeverPresses()
    {
        var script = new MatcherScript(("a", "F9"));

        script.Matcher.Resync(new ScriptedKeyState().Hold("F9").Hold("LeftCtrl"));

        Assert.Empty(script.Fired);
        Assert.Equal(0, script.Matcher.TrackedInputCount);
    }

    [Fact]
    public void ResyncAsksOnlyAboutTrackedKeys()
    {
        var script = new MatcherScript(("a", "F9")).Play("F9+ A+ B+");
        var state = new ScriptedKeyState().Hold("F9");

        script.Matcher.Resync(state);

        Assert.Equal(1, state.Queries);
    }

    [Fact]
    public void ReleaseAllReleasesEverythingInPressOrderAndKeepsTrackingHeldKeys()
    {
        var script = new MatcherScript(("a", "F9"), ("b", "Mouse4"), ("c", "Ctrl+F10")).Play("F9+ Mouse4+ Ctrl+ F10+");

        script.Matcher.ReleaseAll();

        Assert.Equal(["+a", "+b", "+c", "-a", "-b", "-c"], script.Fired);
        Assert.Equal(4, script.Matcher.TrackedInputCount);

        // The keys are still down, so these are auto-repeats, not presses.
        script.Clear().Play("F9+ F10+ F9+");
        Assert.Empty(script.Fired);

        // Ctrl is still held: pressing F10 again is Ctrl+F10.
        script.Play("F10- F10+ F9- F9+");
        Assert.Equal(["+c", "+a"], script.Fired);
    }

    [Fact]
    public void ReleaseAllReleasesEverythingEvenWhenAHandlerThrows()
    {
        var script = new MatcherScript(("a", "F9"), ("b", "F10")).Play("F9+ F10+");
        var thrown = false;
        script.Matcher.ActionTriggered += (in HotkeyActionEvent action) =>
        {
            if (!action.IsPressed && !thrown)
            {
                thrown = true;
                throw new InvalidOperationException("The handler failed.");
            }
        };

        Assert.Throws<InvalidOperationException>(script.Matcher.ReleaseAll);

        Assert.Equal(["+a", "+b", "-a", "-b"], script.Fired);
        Assert.Equal(0, script.Matcher.PressedCount);

        // The keys still release and press normally.
        script.Clear().Play("F9- F10- F9+ F9-");
        Assert.Equal(["+a", "-a"], script.Fired);
    }

    [Fact]
    public void UnboundKeysProduceNothingAndLeaveNoTrace()
    {
        var script = new MatcherScript(("a", "Ctrl+F9"));

        // Typing a sentence, with key-ups lost for some keys.
        script.Play("Shift+ H+ Shift- E+ E- L+ L- L+ O+ Space+ Space- W+ O- R+ D+");

        Assert.Empty(script.Fired);
        Assert.Equal(0, script.Matcher.TrackedInputCount);
    }

    [Fact]
    public void OnlyModifierKeysAndBoundKeysAreTracked()
    {
        var script = new MatcherScript(("a", "F9")).Play("Ctrl+ F9+ A+ B+ C+");

        Assert.Equal(2, script.Matcher.TrackedInputCount);

        script.Play("Ctrl- F9-");

        Assert.Equal(0, script.Matcher.TrackedInputCount);
    }

    [Fact]
    public void InputEventsDoNotRevealTheirKeyWhenPrinted()
    {
        var input = InputEvent.ForKey(KeyId.Parse("Q"), isDown: true, timestamp: 0);

        Assert.DoesNotContain("Q", input.ToString(), StringComparison.Ordinal);
        Assert.Equal(typeof(InputEvent).FullName, input.ToString());
    }

    [Fact]
    public void TheMapCannotBeNull()
    {
        var matcher = new HotkeyMatcher();

        Assert.Throws<ArgumentNullException>(() => matcher.SetMap(null!, new ScriptedKeyState()));
        Assert.Throws<ArgumentNullException>(() => matcher.SetMap(HotkeyMap.Empty, null!));
        Assert.Throws<ArgumentNullException>(() => matcher.Resync(null!));
    }
}
