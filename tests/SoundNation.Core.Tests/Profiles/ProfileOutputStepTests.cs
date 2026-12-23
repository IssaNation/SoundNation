using System.Collections.Immutable;
using SoundNation.Core.Outputs;
using SoundNation.Core.Profiles;

namespace SoundNation.Core.Tests.Profiles;

public sealed class ProfileOutputStepTests
{
    // A profile has taken all from the speakers to the headset, or only the main output and what the user hears of SoundNation.
    private static readonly ProfileOutput All = Noted("headset", ["headset"], ["headset"], ["headset"]);
    private static readonly ProfileOutput NotCalls = Noted("headset", ["headset"], [], ["headset"]);

    [Fact]
    public void AProfileTakesAlongWhatIsTogetherAndNotesIt()
    {
        AssertIs(Find(null, "headset", "speakers", "speakers", "speakers"), new("headset", true, true, true), All);
        AssertIs(Find(null, "headset", "speakers", "tv", "speakers"), new("headset", true, false, true), NotCalls);
        AssertIs(Find(null, "headset", "speakers", "speakers", null), new("headset", true, true, false), Noted("headset", ["headset"], ["headset"], []));
        AssertIs(Find(null, "headset", "speakers", "headset", "headset"), new("headset", true, false, false), Noted("headset", ["headset"], [], []));
        AssertIs(Find(null, "headset", null, null, null), new("headset", true, true, false), Noted("headset", ["headset"], ["headset"], []) with { Before = null });
    }

    [Fact]
    public void NothingIsNotedForADeviceThatWasInUseAnyway() => AssertIsNothing(Find(null, "headset", "HEADSET", "speakers", "speakers"));

    [Fact]
    public void AfterTheProfileWhatWentAlongComesBack()
    {
        AssertIs(Find(All, null, "Headset", "headset", "HEADSET"), new("speakers", true, true, true), All, isBack: true);
        AssertIs(Find(NotCalls, null, "headset", "tv", "headset"), new("speakers", true, false, true), NotCalls, isBack: true);

        // The user has put calls there themselves.
        AssertIs(Find(NotCalls, null, "headset", "headset", "headset"), new("speakers", true, false, true), NotCalls, isBack: true);

        // Or away from there.
        AssertIs(Find(All, null, "headset", "tv", "screen"), new("speakers", true, false, false), Noted("headset", ["headset"], [], []), isBack: true);
    }

    [Fact]
    public void TheNextProfileKeepsTheFirstDeviceInMindAndLeavesWhatDidNotGoAlong()
    {
        AssertIs(Find(NotCalls, "screen", "headset", "headset", "headset"), new("screen", true, false, true), Noted("screen", ["headset", "screen"], [], ["headset", "screen"]));

        // The first device again.
        AssertIs(Find(All, "speakers", "headset", "headset", "headset"), new("speakers", true, true, true), All, isBack: true);
    }

    [Fact]
    public void TheSameDeviceForTheNextProfileKeepsTheNote() => AssertIs(Find(All, "headset", "headset", "headset", "headset"), null, All);

    [Theory]
    [InlineData("screen")]
    [InlineData(null)]
    public void WhatTheUserChoseMeanwhileStays(string? current) => AssertIsNothing(Find(All, null, current, "headset", "headset"));

    [Fact]
    public void ADeviceTheUserChoseMeanwhileIsTheOneToComeBackTo() =>
        AssertIs(Find(All, "tv", "screen", "screen", "headset"), new("tv", true, true, false), Noted("tv", ["tv"], ["tv"], []) with { Before = "screen" });

    [Fact]
    public void ADeviceThatIsNotConnectedIsLeftAlone()
    {
        AssertIsNothing(Find(null, "gone", "speakers", "speakers", "speakers"));
        AssertIsNothing(Find(All with { Before = "gone" }, null, "headset", "headset", "headset"));

        // The profile before had one, and this one has none that can be used.
        AssertIs(Find(All, "gone", "headset", "headset", "headset"), new("speakers", true, true, true), All, isBack: true);
    }

    [Fact]
    public void AfterARefusalBetweenTwoProfilesTheFirstDeviceIsStillTheOneToComeBackTo()
    {
        var note = Find(All, "screen", "headset", "headset", "headset").Note!;
        AssertIs(Find(note, null, "headset", "headset", "headset"), new("speakers", true, true, true), All with { To = "screen" }, isBack: true);
        Assert.Equal("speakers", Find(note, "screen", "headset", "headset", "headset").Note?.Before);
    }

    [Fact]
    public void WhatACrashLeftBehindComesBackAlsoIfWindowsIsBackAlready()
    {
        var note = All with { Main = [] };
        AssertIs(Find(All, null, "speakers", "headset", "headset"), new("speakers", false, true, true), note, isBack: true);
        AssertIs(
            ProfileOutputStep.Find(All, null, new("speakers", "speakers") { Console = "headset" }, "speakers", areCallsAway: false, CanUse),
            new("speakers", true, false, false),
            Noted("headset", ["headset"], [], []),
            isBack: true);

        // Only from a device of a profile, and only what went along.
        AssertIsNothing(Find(All, null, "speakers", "screen", "screen"));
        AssertIsNothing(Find(NotCalls, null, "speakers", "headset", null));

        // Windows only has them there until their own device is back.
        AssertIsNothing(ProfileOutputStep.Find(All, null, new("speakers", "headset"), null, areCallsAway: true, CanUse));
    }

    [Theory]
    [InlineData("headset", "screen")]
    [InlineData("screen", "headset")]
    [InlineData("headset", "headset")]
    public void WhatASwitchLeftBehindGoesAlongWithTheNextOneAndComesBack(string calls, string hearing)
    {
        // From the headset to the screen, but not all of it.
        var note = Find(All, "screen", "headset", "headset", "headset").Note!;
        AssertIs(
            Find(note, "tv", "screen", calls, hearing),
            new("tv", true, true, true),
            Noted("tv", ["screen", "tv"], [calls, "tv"], [hearing, "tv"]));
        AssertIs(Find(note, null, "screen", calls, hearing), new("speakers", true, true, true), Noted("screen", ["screen"], [calls], [hearing]), isBack: true);

        // Another profile with the same device brings together what belongs together.
        AssertIs(
            Find(note, "screen", "screen", calls, hearing),
            new("screen", false, calls != "screen", hearing != "screen"),
            Noted("screen", ["screen"], calls == "screen" ? ["screen"] : ["headset", "screen"], hearing == "screen" ? ["screen"] : ["headset", "screen"]));
    }

    [Fact]
    public void WhatDidNotComeBackIsStillToBeTakenBackAlsoAfterTheNextProfile()
    {
        var note = All.Keep(new("speakers", "headset"), "speakers")!;
        Assert.Equal(Noted("headset", [], ["headset"], []), note);
        AssertIs(Find(note, null, "speakers", "headset", "speakers"), new("speakers", false, true, false), note, isBack: true);

        // Also if the next profile wants the device that the sound is back on.
        AssertIs(Find(note, "speakers", "speakers", "headset", "speakers"), new("speakers", false, true, false), note, isBack: true);
        AssertIs(Find(note, "screen", "speakers", "headset", "speakers"), new("screen", true, true, true), Noted("screen", ["screen"], ["headset", "screen"], ["screen"]));

        // Or if it wants the one where the calls are still.
        AssertIs(Find(note, "headset", "speakers", "headset", "speakers"), new("headset", true, false, true), All);
    }

    [Fact]
    public void OnceAPartIsSeenElsewhereTheDevicesItIsNotOnBelongToTheUserAgain()
    {
        var note = Find(All, "screen", "headset", "headset", "headset").Note!;
        Assert.Equal(Noted("screen", ["screen"], ["screen"], ["headset"]), note.Keep(new("screen", "screen"), "headset"));
        Assert.Equal(Noted("screen", ["screen"], [], ["screen"]), note.Keep(new("screen", "tv"), "screen"));
        Assert.Equal(Noted("screen", ["headset"], [], []), note.Keep(new("speakers", "speakers") { Console = "headset" }, null));

        // All is where it was, or the user has chosen another output.
        Assert.Null(note.Keep(new("speakers", "speakers"), "speakers"));
        Assert.Null(note.Keep(new("tv", "headset"), "headset"));
    }

    [Fact]
    public void WhileADeviceOfAProfileIsGoneWhatWindowsHasMovedAwayMayComeBackToIt()
    {
        Assert.Equal(All, All.Keep(new("tv", "tv"), "headset", device => device != "headset"));
        Assert.Null(All.Keep(new("tv", "tv"), "headset", _ => true));

        // But not to one that it had left before.
        var note = Find(All, "screen", "headset", "headset", "headset").Note!;
        Assert.Equal(Noted("screen", ["screen"], ["screen"], ["screen"]), note.Keep(new("screen", "screen"), "screen", device => device != "headset"));
    }

    [Fact]
    public void WhatTheUserMovesAwayIsTheirs()
    {
        Assert.Equal(All, All.LetGo(null, "HEADSET"));
        Assert.Equal(All, All.LetGo("Headset", "headset"));
        Assert.Equal(NotCalls, All.LetGo("tv", "headset"));
        Assert.Equal(Noted("headset", ["headset"], ["headset"], []), All.LetGo(null, "tv"));
        Assert.Null(Noted("headset", [], ["headset"], []).LetGo("speakers", null));
    }

    // The app finds the step, saves the note, and finds the step once more before it switches.
    [Fact]
    public void OnceTheNoteIsSavedTheSameStepIsFoundAndAllComesBackAfterIt()
    {
        ImmutableArray<string>[] lists = [[], ["headset"], ["screen"], ["headset", "screen"]];
        string?[] devices = ["speakers", "headset", "screen", "tv", null];
        var count = 0;
        foreach (var (main, calls, hearing) in from main in devices from calls in devices from hearing in devices select (main, calls, hearing))
        {
            foreach (var note in from mains in lists from callses in lists from hearings in lists select Noted("screen", mains, callses, hearings))
            {
                foreach (var wanted in new[] { null, "speakers", "headset", "screen", "gone" })
                {
                    var step = Find(note, wanted, main, calls, hearing);
                    Assert.Equal(step, Find(step.Note, wanted, main, calls, hearing));
                    if (step.Switch is not { } plan)
                    {
                        continue;
                    }

                    count++;
                    var (newMain, newCalls, newHearing) = (plan.ChangesMain ? plan.Target : main, plan.ChangesCommunications ? plan.Target : calls, plan.ChangesHearing ? plan.Target : hearing);
                    var after = step.Note?.Keep(new(newMain, newCalls), newHearing);
                    if (step.IsBack)
                    {
                        Assert.Null(after);
                        continue;
                    }

                    // The way back moves what belongs to a profile, and nothing else.
                    Assert.NotNull(after);
                    var back = Find(after, null, newMain, newCalls, newHearing);
                    var before = main is not null && note.Keep(new(main, calls), hearing) is not null && note.Main.Contains(main) ? "speakers" : main;
                    if (before is null)
                    {
                        Assert.Null(back.Switch);
                        continue;
                    }

                    Assert.Equal((true, before), (back.IsBack, back.Switch?.Target));
                    Assert.Equal(plan.ChangesCommunications || (!after.Calls.IsEmpty && newCalls != before), back.Switch!.ChangesCommunications);
                    Assert.Equal(plan.ChangesHearing || (!after.Hearing.IsEmpty && newHearing != before), back.Switch.ChangesHearing);
                }
            }
        }

        Assert.True(count > 1000, $"{count}");
    }

    private static bool CanUse(string device) => device is "speakers" or "headset" or "screen" or "tv";

    private static ProfileOutput Noted(string to, ImmutableArray<string> main, ImmutableArray<string> calls, ImmutableArray<string> hearing) =>
        new() { Before = "speakers", To = to, Main = main, Calls = calls, Hearing = hearing };

    private static ProfileOutputStep Find(ProfileOutput? note, string? wanted, string? main, string? calls, string? hearing) =>
        ProfileOutputStep.Find(note, wanted, new(main, calls), hearing, areCallsAway: false, CanUse);

    private static void AssertIs(ProfileOutputStep step, OutputSwitch? plan, ProfileOutput? note, bool isBack = false)
    {
        Assert.Equal(plan, step.Switch);
        Assert.Equal(note, step.Note);
        Assert.Equal(isBack, step.IsBack);
    }

    private static void AssertIsNothing(ProfileOutputStep step) => AssertIs(step, null, null);
}
