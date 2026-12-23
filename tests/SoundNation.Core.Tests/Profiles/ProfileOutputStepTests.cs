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
        var step = Find(Note, "screen", "headset");
        var note = step.ToNote(step.Plan(new("headset", "speakers"), "headset", areCallsAway: false));
        Assert.Equal(new() { Before = "speakers", To = "screen", Left = "headset", Calls = false, Hearing = true }, note);

        // Windows stayed.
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
    public void WithoutATargetThereIsNothingToPlan() =>
        Assert.Throws<InvalidOperationException>(() => Find(null, null, "speakers").Plan(new("speakers", "speakers"), null, areCallsAway: false));

    private static ProfileOutputStep Find(ProfileOutput? note, string? wanted, string? current) =>
        ProfileOutputStep.Find(note, wanted, current, id => id is "speakers" or "headset" or "screen");
}
