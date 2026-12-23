using System.Diagnostics.CodeAnalysis;
using SoundNation.Core.Outputs;
using SoundNation.Core.Profiles;

namespace SoundNation.Core.Tests.Profiles;

public sealed class ProfileOutputStepTests
{
    private static readonly ProfileOutput Note = new() { Before = "speakers", To = "headset", Calls = false, Hearing = true };

    [Fact]
    public void AProfileSwitchesToItsDeviceAndNotesTheOneBefore()
    {
        var step = Find(null, "headset", "speakers");
        Assert.Equal(("headset", "speakers", false), (step.Target, step.Before, step.IsBack));
        Assert.True(step is { MayMoveCalls: true, MayMoveHearing: true });
    }

    [Fact]
    public void NothingIsNotedForADeviceThatWasInUseAnyway()
    {
        var step = Find(null, "headset", "HEADSET");
        Assert.True(step is { Target: null, KeepsNote: false });
    }

    [Fact]
    public void AfterTheProfileTheDeviceBeforeComesBackWithWhatWentAlong()
    {
        var step = Find(Note, null, "Headset");
        Assert.Equal(("speakers", true), (step.Target, step.IsBack));
        Assert.True(step is { MayMoveCalls: false, MayMoveHearing: true, KeepsNote: false });
    }

    [Fact]
    public void TheNextProfileKeepsTheFirstDeviceInMindAndLeavesWhatDidNotGoAlong()
    {
        var step = Find(Note, "screen", "headset");
        Assert.Equal(("screen", "speakers", false), (step.Target, step.Before, step.IsBack));
        Assert.True(step is { MayMoveCalls: false, MayMoveHearing: true });
    }

    [Fact]
    public void TheSameDeviceForTheNextProfileKeepsTheNote() => Assert.True(Find(Note, "headset", "headset") is { Target: null, KeepsNote: true });

    [Theory]
    [InlineData("screen")]
    [InlineData(null)]
    public void WhatTheUserChoseMeanwhileStays(string? current) => Assert.True(Find(Note, null, current) is { Target: null, KeepsNote: false });

    [Fact]
    public void ADeviceTheUserChoseMeanwhileIsTheOneToComeBackTo() => Assert.Equal(("headset", "screen"), (Find(Note, "headset", "screen").Target, Find(Note, "headset", "screen").Before));

    [Fact]
    public void ADeviceThatIsNotConnectedIsLeftAlone()
    {
        Assert.True(Find(null, "gone", "speakers") is { Target: null, KeepsNote: false });
        Assert.True(Find(Note with { Before = "gone" }, null, "headset") is { Target: null, KeepsNote: false });

        // The profile before had one, and this one has none that can be used.
        Assert.True(Find(Note, "gone", "headset") is { Target: "speakers", IsBack: true });
    }

    [Fact]
    public void AfterARefusalBetweenTwoProfilesTheFirstDeviceIsStillTheOneToComeBackTo()
    {
        var note = GetNote(Note, "screen", new("headset", "speakers"), "headset");
        AssertIs(note, "speakers", "screen", ["headset"], calls: false, hearing: true);

        // Windows stayed.
        AssertIs(note.Keep(new("headset", "speakers"), "headset"), "speakers", "headset", [], calls: false, hearing: true);
        var back = Find(note, null, "headset");
        Assert.True(back is { Target: "speakers", IsBack: true });
        Assert.Equal(new("speakers", ChangesMain: true, ChangesCommunications: false, ChangesHearing: true), back.Plan(new("headset", "speakers"), "headset", areCallsAway: false));
        Assert.Equal("speakers", Find(note, "screen", "headset").Before);
    }

    [Fact]
    public void WhatACrashLeftBehindComesBackAlsoIfWindowsIsBackAlready()
    {
        var note = Note with { Calls = true };
        var step = Find(note, null, "speakers");
        Assert.True(step is { Target: "speakers", IsBack: true });
        Assert.Equal(new("speakers", ChangesMain: false, ChangesCommunications: true, ChangesHearing: true), step.Plan(new("speakers", "headset"), "headset", areCallsAway: false));
        Assert.Equal(new("speakers", ChangesMain: true, ChangesCommunications: false, ChangesHearing: false), step.Plan(new("speakers", "speakers") { Console = "headset" }, "speakers", areCallsAway: false));

        // Only from a device of a profile, and only what went along.
        Assert.Equal(new("speakers", ChangesMain: false, ChangesCommunications: false, ChangesHearing: false), step.Plan(new("speakers", "screen"), "screen", areCallsAway: false));
        Assert.False(Find(Note, null, "speakers").Plan(new("speakers", "headset"), null, areCallsAway: false).ChangesCommunications);
        Assert.False(step.Plan(new("speakers", "headset"), null, areCallsAway: true).ChangesCommunications);
    }

    [Fact]
    public void OnceAllIsOnTheNextDeviceTheOneBeforeBelongsToTheUserAgain()
    {
        var note = GetNote(Note with { Calls = true }, "screen", new("headset", "headset"), "headset");
        AssertIs(note, "speakers", "screen", ["headset"], calls: true, hearing: true);
        note = note.Keep(new("screen", "screen"), "screen");
        AssertIs(note, "speakers", "screen", [], calls: true, hearing: true);
        Assert.True(Find(note, null, "headset") is { Target: null, KeepsNote: false });
        Assert.True(Find(note, null, "screen") is { Target: "speakers", IsBack: true });
    }

    [Theory]
    [InlineData("headset", "screen")]
    [InlineData("screen", "headset")]
    [InlineData("headset", "headset")]
    public void WhatASwitchLeftBehindGoesAlongWithTheNextOneAndComesBack(string calls, string hearing)
    {
        // From the headset to the screen, but not all of it.
        OutputDefaults now = new("screen", calls);
        var note = GetNote(Note with { Calls = true }, "screen", new("headset", "headset"), "headset").Keep(now, hearing);
        AssertIs(note, "speakers", "screen", ["headset"], calls: true, hearing: true);

        Assert.Equal(new("tv", ChangesMain: true, ChangesCommunications: true, ChangesHearing: true), Find(note, "tv", "screen").Plan(now, hearing, areCallsAway: false));
        note = GetNote(note, "tv", now, hearing);
        AssertIs(note, "speakers", "tv", ["headset", "screen"], calls: true, hearing: true);

        // Again not all.
        now = new("tv", calls);
        note = note.Keep(now, "tv");
        AssertIs(note, "speakers", "tv", [calls], calls: true, hearing: true);
        Assert.Equal(new("speakers", ChangesMain: true, ChangesCommunications: true, ChangesHearing: true), Find(note, null, "tv").Plan(now, "tv", areCallsAway: false));
    }

    [Fact]
    public void WhatDidNotComeBackIsStillToBeTakenBackAlsoAfterTheNextProfile()
    {
        OutputDefaults now = new("speakers", "headset");
        var note = (Note with { Calls = true }).Keep(now, "speakers");
        AssertIs(note, "speakers", "headset", [], calls: true, hearing: true);
        Assert.Equal(new("speakers", ChangesMain: false, ChangesCommunications: true, ChangesHearing: false), Find(note, null, "speakers").Plan(now, "speakers", areCallsAway: false));

        // Also if the next profile wants the device that the sound is back on.
        Assert.True(Find(note, "speakers", "speakers") is { Target: "speakers", IsBack: true });

        var step = Find(note, "screen", "speakers");
        Assert.Equal(new("screen", ChangesMain: true, ChangesCommunications: true, ChangesHearing: true), step.Plan(now, "speakers", areCallsAway: false));
        AssertIs(GetNote(note, "screen", now, "speakers"), "speakers", "screen", ["headset"], calls: true, hearing: true);

        // Or if it wants the one where the calls are still.
        AssertIs(GetNote(note, "headset", now, "speakers"), "speakers", "headset", [], calls: true, hearing: true);
    }

    [Fact]
    public void NothingIsKeptOnceAllIsWhereItWasOrWhereTheUserPutIt()
    {
        var note = Note with { Calls = true, Left = ["screen"] };
        Assert.Null(note.Keep(new("speakers", "speakers"), "speakers"));
        Assert.Null(note.Keep(new("tv", "speakers"), null));

        // The user has calls on that device themselves.
        Assert.Null(Note.Keep(new("speakers", "headset"), "speakers"));
        Assert.NotNull(note.Keep(new("speakers", "speakers") { Console = "headset" }, "speakers"));
    }

    [Fact]
    public void WithoutATargetThereIsNothingToPlan() =>
        Assert.Throws<InvalidOperationException>(() => Find(null, null, "speakers").Plan(new("speakers", "speakers"), null, areCallsAway: false));

    private static ProfileOutputStep Find(ProfileOutput? note, string? wanted, string? current) =>
        ProfileOutputStep.Find(note, wanted, current, id => id is "speakers" or "headset" or "screen" or "tv");

    // What is saved before a switch.
    private static ProfileOutput GetNote(ProfileOutput? note, string wanted, OutputDefaults now, string? hearing)
    {
        var step = Find(note, wanted, now.Main);
        return step.ToNote(step.Plan(now, hearing, areCallsAway: false), now, hearing);
    }

    private static void AssertIs([NotNull] ProfileOutput? note, string before, string to, string[] left, bool calls, bool hearing)
    {
        Assert.NotNull(note);
        Assert.Equal((before, to, calls, hearing), (note.Before, note.To, note.Calls == true, note.Hearing == true));
        Assert.Equal(left, note.Left);
    }
}
