using SoundNation.Core.Mixer;
using static SoundNation.Core.Tests.Mixer.MixerWorld;

namespace SoundNation.Core.Tests.Mixer;

public class SessionMixerTests
{
    private readonly MixerWorld _world = new();

    private FakeWindows Windows => _world.Windows;

    private MixerSession Shown => Assert.Single(Assert.Single(_world.Snapshot.Apps).Sessions);

    [Fact]
    public void NothingIsWrittenBeforeTheUserMovesSomething()
    {
        _world.Remember(0.8f, isMuted: true);
        var app = _world.Open();
        _world.Start(new());
        _world.Open("other.exe");
        _world.SetOutside(app, volume: 0.3f);
        _world.Settle();
        _world.Move(new() { Settings = new MixerSettings().With(MixerChannel.Game, new(10, IsMuted: true)) });
        _world.Settle();
        _world.Close(app);
        _world.Quit();

        Assert.Equal(0, Windows.SetCount);
        Assert.Equal(0, _world.Journal.SaveCount);
    }

    [Fact]
    public void TheVolumeIsMultipliedAndTheMuteAdded()
    {
        _world.Remember(0.8f, isMuted: false);
        var app = _world.Open();
        _world.Start(new());
        _world.Move(new() { Settings = Level(50).Settings.With(MixerChannel.Other, new(50, IsMuted: true)) });

        Assert.Equal((0.2f, true), (app.Volume, app.IsMuted));
        Assert.Equal(new(20, IsMuted: true), Shown.Level);
        var change = Assert.Single(_world.Snapshot.Changes);
        Assert.Equal((new(80, IsMuted: false), new MixLevel(20, IsMuted: true)), (change.Before, change.Now));
    }

    [Fact]
    public void AnAppThatTheUserMutedElsewhereStaysMuted()
    {
        _world.Remember(1, isMuted: true);
        var app = _world.Open();
        _world.Start(Level(50, isMuted: true));
        _world.Move(new());
        _world.Wait(1);

        Assert.Equal((1, true), (app.Volume, app.IsMuted));
    }

    [Fact]
    public void AChangeElsewhereWinsUntilTheUserMovesSomethingThatAffectsIt()
    {
        var app = _world.Open();
        _world.Start(Level(50));
        _world.Wait(2);
        _world.SetOutside(app, volume: 0.9f);
        _world.Wait(0.2);
        Assert.True(Shown.IsOutside);

        // Neither of these is about its volume.
        _world.Open("other.exe");
        _world.Move(Level(50, isMuted: true));
        _world.Move(new() { Settings = Level(50).Settings.With(MixerChannel.Game, new(10, IsMuted: false)) });
        _world.Settle();
        Assert.Equal(0.9f, app.Volume);

        _world.Move(Level(20));
        Assert.Equal(0.18f, app.Volume, 5);
        Assert.False(_world.Snapshot.Apps[0].Sessions[0].IsOutside);
    }

    [Fact]
    public void WhatAProgramSetsItselfRightAfterItsStartGetsTheLevels()
    {
        _world.Start(Level(50));
        var app = _world.Open();
        _world.SetOutside(app, volume: 0.6f);
        _world.Wait(0.2);
        Assert.Equal(0.3f, app.Volume, 5);
        Assert.False(Shown.IsOutside);
        _world.Quit();
        Assert.Equal(0.6f, app.Volume);
    }

    [Fact]
    public void AnUnmuteElsewhereWinsToo()
    {
        var app = _world.Open();
        _world.Start(Level(50, isMuted: true));
        _world.Wait(2);
        _world.SetOutside(app, isMuted: false);
        _world.Settle();
        Assert.Equal((0.5f, false), (app.Volume, app.IsMuted));

        _world.Quit();
        Assert.Equal((1, false), (app.Volume, app.IsMuted));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OfAMoveHereAndAChangeElsewhereTheLaterOneWins(bool isReported)
    {
        var app = _world.Open();
        _world.Start(Level(50));
        _world.Wait(2);

        // The move waits for its turn, and somebody else is faster.
        _world.Move(Level(40));
        _world.Move(Level(30));
        Windows.IsReporting = isReported;
        _world.SetOutside(app, volume: 0.9f);
        _world.Wait(isReported ? 1 : 0);
        if (isReported)
        {
            Assert.Equal(0.9f, app.Volume);
        }

        // And the other way round. A change that nobody reported is seen before the next write.
        _world.Move(Level(20));
        _world.Wait(1);
        Assert.Equal(0.18f, app.Volume, 5);
    }

    [Fact]
    public void AChangeElsewhereWinsAlsoIfItIsFoundBeforeItIsReported()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.Start(Level(50));
        _world.Wait(2);
        _world.Move(Level(40));
        _world.Move(Level(30), isAtOnce: false);

        // The end of one process has the other one looked at.
        _world.Close(first, isAtOnce: false);
        _world.SetOutside(second, volume: 0.9f, isAtOnce: false);
        _world.Wait(1);
        Assert.Equal(0.9f, second.Volume);
    }

    [Fact]
    public void WindowsRemembersTheLastOfTwoRestorationsAfterACrash()
    {
        _world.Start(Level(50, isMuted: true));
        var app = _world.Open();
        _world.Wait(2);

        // Between the volume and the mute. Windows still has to store that when the app has ended for the second time.
        _world.CrashSoon(2);
        _world.Close(app);
        Assert.False(_world.IsRunning);
        _world.Start(new());
        _world.Close(_world.Open());
        _world.Settle();
        _world.AssertUntouched();
    }

    [Fact]
    public void WindowsRemembersWhatTheUserChoseInTheProcessThatGoesOn()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.Start(Level(50));
        _world.Wait(2);
        _world.SetOutside(second, volume: 0.6f);
        _world.Settle();
        _world.Close(first);
        _world.Settle();
        _world.Close(second);
        _world.Settle();
        Assert.Equal((0.6f, false), Windows.Remembered(first.Id));
    }

    [Fact]
    public void WindowsRemembersWhatTheUserChoseRightAfterARestartOfTheApp()
    {
        _world.Start(Level(50));
        _world.Close(_world.Open());
        var again = _world.Open();
        _world.Wait(2);
        _world.SetOutside(again, volume: 0.6f);
        _world.Wait(0.5);
        _world.Close(again);
        _world.Settle();
        Assert.Equal((0.6f, false), Windows.Remembered(again.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachOfTwoProcessesGetsItsOwnValuesBackAfterACrash(bool isMutedFirst)
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.SetOutside(isMutedFirst ? first : second, volume: 0.9f, isMuted: true);
        _world.SetOutside(isMutedFirst ? second : first, volume: 0.3f, isMuted: false);
        _world.Start(Level(50) with { IsAllMuted = true });
        _world.Settle();
        Assert.Equal((true, true), (first.IsMuted, second.IsMuted));

        // One that the user sets while everything runs.
        _world.SetOutside(second, volume: 0.35f);
        _world.Settle();
        _world.Crash();
        _world.Settle();
        _world.Start(new());
        _world.Settle();
        _world.AssertUntouched();
        Assert.Empty(_world.Journal.OnDisk.Entries);
    }

    [Fact]
    public void AProgramWhoseProcessesDifferIsNotWrittenWithoutAWish()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.SetOutside(first, volume: 0.9f, isMuted: true);
        _world.SetOutside(second, volume: 0.3f);
        _world.Start(new());
        _world.Settle();
        _world.Close(first);
        var third = _world.Open();
        _world.SetOutside(third, volume: 0.4f);
        _world.Settle();
        _world.Close(second);
        _world.SetOutside(third, volume: 0.45f);
        _world.Settle();
        _world.Quit();
        Assert.Equal(0, Windows.SetCount);
    }

    [Fact]
    public void AChangeElsewhereThatIsReportedLateIsNotOverwritten()
    {
        var app = _world.Open();
        _world.Start(Level(50));
        _world.Wait(2);
        _world.Move(Level(40));
        _world.Move(Level(30));

        // The next write comes upon it before the report about it is there.
        Windows.IsReporting = false;
        _world.SetOutside(app, volume: 0.8f, isAtOnce: false);
        _world.Wait(0.06);
        Windows.Report(app);
        _world.Wait(1);
        Assert.Equal(0.8f, app.Volume);
    }

    [Fact]
    public void WhatWindowsRefusesIsTriedAgain()
    {
        var app = _world.Open();
        _world.Start(new() { IsAllMuted = true });
        _world.Wait(2);
        Assert.True(app.IsMuted);

        Windows.Refuses = _ => true;
        _world.Move(new());
        _world.Wait(3);
        Assert.True(app.IsMuted);
        Assert.NotEmpty(_world.Snapshot.Changes);

        Windows.Refuses = _ => false;
        _world.Settle();
        Assert.False(app.IsMuted);
        Assert.Empty(_world.Journal.OnDisk.Entries);
    }

    [Fact]
    public void AnAppThatEndsWhileWindowsRefusesIsPutBackAMomentLater()
    {
        var app = _world.Open();
        _world.Start(Level(50, isMuted: true));
        _world.Settle();
        Windows.Refuses = _ => true;
        _world.Close(app);
        Windows.Refuses = _ => false;
        _world.Wait(14);
        Assert.Equal((1, false), Windows.Remembered(app.Id));
        Assert.Empty(_world.Journal.OnDisk.Entries);
        Assert.True(app.IsReleased);
    }

    [Fact]
    public void WhenOnlyOneValueGoesBackAtTheEndTheOtherIsStillExplained()
    {
        _world.Open();
        _world.Start(Level(50, isMuted: true));
        _world.Settle();
        Windows.Refuses = isMute => !isMute;
        _world.Quit();
        Windows.Refuses = _ => false;

        // Windows has not stored the unmute, so this one starts muted.
        _world.Start(new());
        var next = _world.Open();
        _world.Settle();
        Assert.Equal((1, false), (next.Volume, next.IsMuted));
        _world.AssertUntouched();
        Assert.Empty(_world.Journal.OnDisk.Entries);
    }

    [Fact]
    public void AChangeElsewhereIsWaitedForAlsoWhenAnotherProcessEnds()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.Start(Level(50));
        _world.Wait(2);
        _world.Move(Level(40));
        _world.Move(Level(30));
        Windows.IsReporting = false;
        _world.SetOutside(first, volume: 0.8f, isAtOnce: false);
        _world.Wait(0.06);
        _world.Close(second);
        _world.Wait(0.02);
        Windows.Report(first);
        _world.Wait(1);
        Assert.Equal(0.8f, first.Volume);
    }

    [Fact]
    public void WhatTheUserChoseInOneOfTwoProcessesRightBeforeTheEndStays()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.SetOutside(first, volume: 0.9f);
        _world.SetOutside(second, volume: 0.3f);
        _world.Start(Level(50));
        _world.Settle();
        _world.SetOutside(first, volume: 0.35f, isAtOnce: false);
        _world.Quit();
        _world.Start(new());
        _world.Settle();
        Assert.Equal((0.35f, 0.3f), (first.Volume, second.Volume));
    }

    [Fact]
    public void WhatTheUserChoseWhileTheJournalCannotBeReadStays()
    {
        var app = _world.Open();
        _world.Start(Level(50));
        _world.Wait(1);
        _world.Move(Level(20));
        _world.Wait(1);
        _world.Quit();
        _world.Journal.CanLoad = false;
        _world.Start(new());
        _world.Wait(2);
        _world.SetOutside(app, volume: 0.35f);
        _world.Wait(0.2);
        _world.Journal.CanLoad = true;
        _world.Settle();
        Assert.Equal(0.35f, app.Volume);
    }

    [Fact]
    public void WithoutAJournalNothingIsWrittenEitherWhenAnAppEnds()
    {
        var first = _world.Open();
        _world.Open();
        _world.Start(new());
        _world.Wait(2);
        _world.Journal.CanSave = false;
        _world.Move(Level(50));
        _world.Wait(1);
        _world.Close(first);
        _world.Settle();
        Assert.Equal(0, Windows.SetCount);

        _world.Journal.CanSave = true;
        _world.Settle();
        Assert.Equal(0.5f, Assert.Single(Windows.Sessions).Volume);
    }

    [Fact]
    public void AProgramIsNotTakenForAnotherOneThatHasEnded()
    {
        _world.Start(new() { Settings = new MixerSettings().With(MixerChannel.Game, new(50, IsMuted: true)) });
        Windows.Close(Windows.Open("play.exe", path: @"C:\Steam\steamapps\common\Game\play.exe"));
        var other = Windows.Open("play.exe", path: @"C:\Tools\play.exe");
        _world.Settle();
        Assert.Equal(MixerChannel.Other, Assert.Single(_world.Snapshot.Apps).Channel);
        Assert.Equal((1, false), (other.Volume, other.IsMuted));
    }

    [Fact]
    public void ProcessesThatEndedAreNotNotedForEver()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.SetOutside(first, volume: 0.9f);
        _world.SetOutside(second, volume: 0.3f);
        _world.Start(Level(50));
        for (var i = 0; i < 40; i++)
        {
            var app = _world.Open();
            _world.Wait(0.5);
            _world.Close(app);
            _world.Wait(0.5);
        }

        Assert.InRange(Assert.Single(_world.Journal.OnDisk.Entries).Processes!.Count, 2, 10);
    }

    [Fact]
    public void AnAdjustmentElsewhereThatEndsWhereItBeganIsAChoiceToo()
    {
        var app = _world.Open();
        _world.Start(Level(0));
        _world.Settle();
        for (var i = 1; i <= 20; i++)
        {
            _world.SetOutside(app, volume: (10 - Math.Abs(i - 10)) / 20f);
            _world.Wait(0.05);
        }

        _world.Settle();
        _world.Quit();
        _world.Settle();
        Assert.Equal((0, false), Windows.Remembered(app.Id));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OneOfTwoProcessesThatCouldNotBePutBackIsNotForgotten(int refused)
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.Start(Level(100, isMuted: true));
        _world.Settle();
        var tries = 0;
        Windows.Refuses = isMute => isMute && ++tries == refused;
        _world.Quit();
        Assert.NotEqual(first.IsMuted, second.IsMuted);
        _world.Settle();
        _world.Start(new());
        _world.Settle();
        Assert.Equal((false, false), (first.IsMuted, second.IsMuted));
        Assert.Empty(_world.Journal.OnDisk.Entries);
    }

    [Fact]
    public void OnlyWhatWindowsRefusedIsTriedAgainAndNotForEver()
    {
        var app = _world.Open();
        _world.Start(Level(50, isMuted: true));
        _world.Settle();
        Windows.Refuses = isMute => isMute;
        _world.Close(app);
        var count = Windows.SetCount;
        _world.Wait(10);
        Assert.Equal(count, Windows.SetCount);
        Assert.True(app.IsReleased);
    }

    [Fact]
    public void WhatTheLastProcessHadCountsForTheNextOne()
    {
        var first = _world.Open();
        var second = _world.Open();
        _world.SetOutside(second, isMuted: true);
        _world.Start(Level(100, isMuted: true));
        _world.Settle();
        _world.Close(first);
        _world.Wait(1);
        _world.Close(second);
        _world.Wait(1);
        Assert.True(Windows.Remembered(first.Id).IsMuted);
        var next = _world.Open();
        _world.Settle();
        _world.Quit();
        Assert.True(next.IsMuted);
    }

    [Fact]
    public void WhatAProgramSetsAtItsStartIsNotTakenForAValueThatWasOnlyPossible()
    {
        _world.Start(Level(70));
        var app = _world.Open();
        _world.Settle();
        _world.Move(Level(30));
        _world.Wait(1);
        _world.Close(app);
        _world.Wait(1);
        app = _world.Open(isAtOnce: false);
        _world.SetOutside(app, volume: 0.45f);
        _world.Settle();
        Assert.Equal(0.135f, app.Volume, 5);
        _world.Quit();
        Assert.Equal(0.45f, app.Volume);
    }

    [Fact]
    public void AStartIsNotThroughBeforeEverythingInReachWentBack()
    {
        var app = _world.Open();
        _world.Start(Level(100, isMuted: true));
        _world.Settle();
        _world.Crash();
        Windows.Refuses = _ => true;
        _world.Start(new());
        Assert.True(_world.Snapshot.IsWaiting);
        Windows.Refuses = _ => false;
        _world.Wait(1.1);
        Assert.False(_world.Snapshot.IsWaiting);
        Assert.False(app.IsMuted);
    }

    [Fact]
    public void AllProcessesOfAnAppAreInTheChannelThatIsShown()
    {
        var game = Windows.Open("play.exe", path: @"C:\Steam\steamapps\common\Game\play.exe");
        var other = Windows.Open("play.exe", path: @"C:\Tools\play.exe");
        _world.Start(new() { Settings = new MixerSettings().With(MixerChannel.Game, new(50, IsMuted: false)).With(MixerChannel.Other, new(20, IsMuted: false)) });
        _world.Settle();
        Assert.Equal(MixerChannel.Game, Assert.Single(_world.Snapshot.Apps).Channel);
        Assert.Equal((0.5f, 0.5f), (game.Volume, other.Volume));
    }

    [Fact]
    public void AChangeElsewhereWhileTheJournalIsSavedIsNotOverwritten()
    {
        var app = _world.Open();
        _world.Start(new());
        _world.Wait(2);
        _world.Journal.WhileSaving = () =>
        {
            _world.Journal.WhileSaving = () => { };
            _world.SetOutside(app, volume: 0.9f, isAtOnce: false);
        };
        _world.Move(Level(50));
        _world.Settle();

        Assert.Equal(0.9f, app.Volume);
        Assert.Empty(_world.Journal.OnDisk.Entries);
        _world.Quit();
        Assert.Equal(0.9f, app.Volume);
    }

    [Fact]
    public void AFaderThatMovesIsWrittenAtMostTwentyTimesASecond()
    {
        var app = _world.Open();
        _world.Start(new());
        for (var percent = 99; percent > 0; percent--)
        {
            _world.Move(Level(percent));
            _world.Wait(0.01);
        }

        Assert.InRange(Windows.SetCount, 15, 22);
        _world.Wait(0.1);
        Assert.Equal(0.01f, app.Volume, 5);
    }

    [Fact]
    public void ANewAppDoesNotWaitForAFaderThatMoves()
    {
        _world.Open();
        _world.Start(new());
        _world.Move(new() { Settings = new MixerSettings().With(MixerChannel.Other, new(50, IsMuted: false)) });

        Assert.Equal(0.5f, _world.Open("other.exe").Volume);
    }

    [Fact]
    public void AnAppThatStartsAgainAtOnceDoesNotGetQuieterEachTime()
    {
        _world.Start(Level(50));
        for (var i = 0; i < 5; i++)
        {
            var app = _world.Open();
            Assert.Equal(0.5f, app.Volume);
            _world.Close(app);
        }

        _world.Settle();
        _world.Quit();
        Assert.Equal(1, _world.Open().Volume);
    }

    [Fact]
    public void OneThatWasUnpluggedIsShownUntilItIsPutBack()
    {
        _world.Open();
        _world.Start(Level(50));
        Windows.Unplug("Speakers");
        _world.Settle();
        var change = Assert.Single(_world.Snapshot.Changes);
        Assert.Equal((new(100, IsMuted: false), null), (change.Before, change.Now));
        Assert.False(_world.Restore());

        var app = _world.Open();
        _world.Settle();
        Assert.Equal(1, app.Volume);
        Assert.Empty(_world.Snapshot.Changes);
    }

    [Fact]
    public void RestoringPutsEverythingBackAtOnce()
    {
        var app = _world.Open();
        _world.Start(Level(50, isMuted: true));
        _world.Move(Level(40));
        Assert.True(_world.Restore());
        Assert.Equal((1, false), (app.Volume, app.IsMuted));
        Assert.Empty(_world.Snapshot.Changes);
    }

    [Fact]
    public void WithAJournalThatCannotBeWrittenNothingIsChanged()
    {
        var app = _world.Open();
        _world.Start(new());
        _world.Journal.CanSave = false;
        _world.Move(Level(50));
        _world.Settle();
        Assert.Equal(1, app.Volume);
        Assert.Equal(MixerProblem.NoJournal, _world.Snapshot.Problem);

        _world.Journal.CanSave = true;
        _world.Settle();
        Assert.Equal(0.5f, app.Volume);
        Assert.Equal(MixerProblem.None, _world.Snapshot.Problem);

        // The way back needs no journal.
        _world.Journal.CanSave = false;
        _world.Move(new());
        Assert.Equal(1, app.Volume);
    }

    [Fact]
    public void WithAJournalThatCannotBeReadNothingIsChangedOrTakenForTheUsersChoice()
    {
        var app = _world.Open();
        _world.Start(Level(50));
        _world.Crash();
        _world.Journal.CanLoad = false;
        _world.Start(Level(80));
        _world.Settle();
        Assert.Equal(0.5f, app.Volume);
        Assert.Equal(MixerProblem.NoJournal, _world.Snapshot.Problem);
        Assert.False(_world.Restore());
        _world.Quit();
        Assert.Equal(0.5f, app.Volume);

        _world.Start(Level(80));
        _world.Journal.CanLoad = true;
        _world.Settle();
        Assert.Equal(0.8f, app.Volume);
        _world.Quit();
        Assert.Equal(1, app.Volume);
    }

    [Fact]
    public void ANoteAboutARemovedProgramIsDropped()
    {
        _world.Open();
        _world.Start(Level(50));
        _world.Crash();
        Windows.LosePower();
        _world.IsProgramGone = true;
        _world.Start(new());

        Assert.Empty(_world.Journal.OnDisk.Entries);
        Assert.Empty(_world.Snapshot.Changes);
    }

    [Fact]
    public void WhatFeedsAMicrophoneIsNeitherShownNorChanged()
    {
        var cable = Windows.Open(App, "Cable", feedsMicrophone: true);
        var others = Windows.Open(App, "Headset");
        _world.Start(Level(50) with { IsAllMuted = true, OthersDeviceId = "HEADSET" });
        Assert.Equal((1, 1), (cable.Volume, others.Volume));
        Assert.Empty(_world.Snapshot.Apps);

        // The user chooses another device for others, and back.
        _world.Move(Level(50) with { OthersDeviceId = "Cable" });
        Assert.Equal((1, 0.5f), (cable.Volume, others.Volume));
        _world.Move(Level(50) with { OthersDeviceId = "Headset" });
        _world.Wait(1);
        Assert.Equal((1, 1), (cable.Volume, others.Volume));
    }

    [Fact]
    public void AnAppThatIsLeftAloneGetsItsOwnValuesBackAndKeepsThem()
    {
        var app = _world.Open();
        _world.Start(Level(50));
        var alone = Level(50).Settings.With(App, choice => choice with { LeftAlone = true });
        _world.Move(new() { Settings = alone });
        _world.Move(new() { Settings = alone.With(MixerChannel.Other, new(10, IsMuted: true)), IsAllMuted = true });
        _world.Settle();

        Assert.Equal((1, false), (app.Volume, app.IsMuted));
        Assert.True(Assert.Single(_world.Snapshot.Apps).IsLeftAlone);
    }

    [Fact]
    public void AllSessionsOfAProgramAreOneApp()
    {
        _world.Open("App.exe");
        _world.Open(App, "Headset");
        _world.Open("other.exe");
        _world.Start(Level(50));

        Assert.Equal([(App, 2), ("other.exe", 1)], _world.Snapshot.Apps.Select(app => (app.Key, app.Sessions.Length)));
        Assert.All(_world.Snapshot.Apps[0].Sessions, session => Assert.Equal(50, session.Level.Percent));
    }

    [Fact]
    public void TheMetersShowWhatIsHeard()
    {
        var app = _world.Open();
        var other = _world.Open("other.exe");
        var silent = Windows.Open("silent.exe", isActive: false);
        (app.Peak, other.Peak, silent.Peak) = (0.8f, 0.6f, 1);
        _world.Start(Level(50));

        Assert.Equal(0.4f, _world.Meters.Apps[App], 5);
        Assert.Equal(0.6f, _world.Meters.Channels[(int)MixerChannel.Other], 5);
        Assert.False(_world.Meters.Apps.ContainsKey("silent.exe"));

        _world.Move(Level(50, isMuted: true));
        _world.Wait(1);
        Assert.False(_world.Meters.Apps.ContainsKey(App));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 0.5f)]
    public void WhatAProgramStartsWithAfterQuittingIsOnlySoundNationsForAMoment(double secondsLater, float expected)
    {
        _world.Start(Level(50));
        _world.Close(_world.Open());
        _world.Quit();
        var app = _world.Open();
        if (secondsLater > 5)
        {
            // By now it is what somebody wants.
            _world.SetOutside(app, volume: 0.5f);
        }

        _world.Wait(secondsLater);
        _world.Start(new());
        _world.Settle();
        Assert.Equal(expected, app.Volume);
        Assert.Empty(_world.Journal.OnDisk.Entries);
    }

    [Fact]
    public void SessionsAreLetGoOf()
    {
        _world.Start(Level(50));
        var ended = _world.Open();
        _world.Close(ended);
        Assert.False(ended.IsReleased);
        _world.Settle();
        Assert.True(ended.IsReleased);

        var running = _world.Open();
        _world.Quit();
        Assert.True(running.IsReleased);
    }

    /// <summary>
    /// The user, the programs, crashes and a full disk in any order. <see cref="MixerWorld"/> checks each write; at the end all has to be the user's.
    /// </summary>
    [Fact]
    public void WhateverHappensEverythingGoesBack()
    {
        for (var seed = 0; seed < 3000; seed++)
        {
            var random = new Random(seed);
            var world = new MixerWorld();
            string[] programs = [App, "other.exe", "discord.exe"];

            // Values that SoundNation does not come upon by itself.
            var outside = 0.9f;
            try
            {
                for (var step = 0; step < 40; step++)
                {
                    var sessions = world.Windows.Sessions;
                    var session = sessions.Count == 0 ? null : sessions[random.Next(sessions.Count)];
                    var isAtOnce = random.Next(3) > 0;
                    switch (random.Next(14))
                    {
                        case 0 or 1 or 2:
                            world.Move(RandomWish(), isAtOnce);
                            break;
                        case 3 or 4 when sessions.Count < 5:
                            var program = programs[random.Next(3)];
                            if (random.Next(10) == 0 || sessions.All(other => other.Key != program))
                            {
                                world.Open(program, isAtOnce: isAtOnce);
                            }

                            break;
                        case 5 when session is not null:
                            world.Close(session, isAtOnce);
                            break;
                        case 6 when session is not null:
                            outside += 0.001f;
                            world.SetOutside(session, volume: outside, isAtOnce: isAtOnce);

                            break;
                        case 7 when session is not null && world.Wish.For(session.Key, session.ProgramPath).IsMuted:
                            world.SetOutside(session, isMuted: false, isAtOnce: isAtOnce);

                            break;
                        case 11:
                            // Windows does not take anything for a moment.
                            world.Windows.Refuses = isMute => isMute == (seed % 2 == 0);
                            if (session is not null && random.Next(2) == 0)
                            {
                                world.Close(session);
                            }
                            else
                            {
                                world.Move(RandomWish());
                            }

                            world.Windows.Refuses = _ => false;

                            // Until it was tried again and Windows has stored that. An app that starts sooner can get what the user chose before.
                            world.Settle();
                            break;
                        case 8:
                            world.CrashSoon(random.Next(1, 12));
                            break;
                        case 9:
                            // For five seconds more a program can start with a value of SoundNation. Only a SoundNation that is there again at once can know that.
                            world.Quit();
                            world.CrashSoon(int.MaxValue);
                            if (world.Journal.CanLoad && random.Next(2) == 0)
                            {
                                world.Start(RandomWish());
                            }
                            else
                            {
                                world.Settle();
                            }

                            break;
                        case 10:
                            world.Journal.CanSave = random.Next(3) > 0;
                            world.Journal.CanLoad = random.Next(3) > 0;
                            if (!world.Journal.CanLoad)
                            {
                                // Not in the seconds after quitting, for the same reason.
                                world.Settle();
                            }

                            break;
                        default:
                            world.Wait(random.NextDouble() * (random.Next(4) == 0 ? 8 : 0.2));
                            break;
                    }

                    if (!world.IsRunning && random.Next(2) == 0)
                    {
                        world.Start(RandomWish());
                    }
                }

                world.CrashSoon(int.MaxValue);
                world.Journal.CanLoad = world.Journal.CanSave = true;
                if (random.Next(2) == 0)
                {
                    world.Crash();
                }
                else
                {
                    world.Quit();
                }

                world.Start(new());
                foreach (var program in programs.Where(program => world.Windows.Sessions.All(session => session.Key != program)))
                {
                    world.Open(program);
                }

                world.Settle();
                world.AssertUntouched();
                Assert.Empty(world.Journal.OnDisk.Entries);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Seed {seed}: {exception.Message}\n{string.Join('\n', world.History)}", exception);
            }

            MixerWish RandomWish() => new()
            {
                Settings = Level(random.Next(4) == 0 ? 100 : random.Next(1, 80), random.Next(4) == 0).Settings
                    .With(MixerChannel.Chat, new(random.Next(3) == 0 ? 100 : random.Next(1, 80), random.Next(4) == 0))
                    .With("other.exe", app => app with { LeftAlone = random.Next(4) == 0 }),
                IsAllMuted = random.Next(8) == 0,
            };
        }
    }
}
