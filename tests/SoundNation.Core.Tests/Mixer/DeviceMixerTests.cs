using SoundNation.Core.Mixer;
using static SoundNation.Core.Tests.Mixer.DeviceWorld;

namespace SoundNation.Core.Tests.Mixer;

public class DeviceMixerTests
{
    private readonly DeviceWorld _world = new();

    [Fact]
    public void AChoiceIsForAllThreeRolesAndStaysWhenSoundNationEnds()
    {
        _world.Open();
        _world.Start();
        Assert.True(_world.Snapshot.CanChooseDevice);
        Assert.Equal(new(MixerDeviceKind.Default), _world.TheApp.Device);
        Assert.Empty(_world.Snapshot.DeviceChanges);

        _world.Choose("Headset");
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[AppFile]);
        Assert.Equal((new(MixerDeviceKind.Chosen, "Headset", "The Headset"), MixerDeviceProblem.None), (_world.TheApp.Device!, _world.TheApp.DeviceProblem));
        Assert.Equal(
            new(AppFile, "app", new(MixerDeviceKind.Chosen, "Headset", "The Headset"), new(MixerDeviceKind.Default), IsRunning: true, IsToPutBack: false),
            Assert.Single(_world.Snapshot.DeviceChanges));

        _world.Quit();
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[AppFile]);
        _world.Start();
        Assert.True(_world.Restore());
        Assert.Equal(new(MixerDeviceKind.Default), _world.TheApp.Device);
        _world.AssertUntouched();
    }

    [Fact]
    public void WhatWasThereBeforeTheFirstChangeGoesBack()
    {
        _world.SetOutside(AppFile, "Speakers", AppDeviceRole.Multimedia, AppDeviceRole.Console);
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Choose("Monitor");
        _world.Choose(null);
        _world.Choose("Headset");
        var note = new DeviceNote("Speakers", "Headset");
        Assert.Equal(
            new() { Program = AppFile, App = "app", Console = note, Multimedia = note, Communications = new("", "Headset") },
            Assert.Single(_world.Journal.OnDisk.Programs));
        Assert.True(_world.Restore());
        _world.AssertUntouched();
    }

    [Fact]
    public void ChoosingTheOldDeviceEndsTheNote()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Choose(null);
        _world.AssertUntouched();
    }

    [Fact]
    public void WhatIsChosenInWindowsAfterwardsStays()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.SetOutside(AppFile, "Monitor");

        // Nobody tells, so it is seen when somebody looks.
        _world.Look();
        Assert.Equal("Monitor", _world.TheApp.Device?.Id);
        Assert.Empty(_world.Snapshot.DeviceChanges);
        Assert.True(_world.Restore());
        _world.AssertUntouched();
    }

    [Fact]
    public void AllProgramsOfTheAppGetIt()
    {
        _world.Open(AppFile, 1);
        _world.Open(AppFile, 2);
        _world.Open(HelperFile, 3);
        _world.Open(OtherFile, 4);
        _world.Start();
        _world.Choose("Headset");
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[AppFile]);
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[HelperFile]);
        Assert.Equal(["", "", ""], _world.Devices[OtherFile]);

        // Both processes of the first one share it.
        Assert.Equal(6, _world.Devices.SetCount);
        _world.SetOutside(HelperFile, "Monitor");
        _world.Look();
        Assert.Equal(new(MixerDeviceKind.Mixed), _world.Snapshot.Apps[0].Device);
    }

    [Fact]
    public void WhatWindowsDoesNotSayIsNotChanged()
    {
        _world.Open();
        _world.Start();
        _world.Devices.IsSilent = (_, _) => true;
        _world.Choose("Headset");
        Assert.Equal((0, MixerDeviceKind.Unknown, MixerDeviceProblem.Refused), (_world.Devices.SetCount, _world.TheApp.Device!.Kind, _world.TheApp.DeviceProblem));
        Assert.Empty(_world.Journal.OnDisk.Programs);

        // Not saying anything does not mean that somebody else changed it.
        _world.Devices.IsSilent = (_, _) => false;
        _world.Choose("Headset");
        _world.Devices.IsSilent = (_, _) => true;
        _world.Look();
        Assert.Single(_world.Journal.OnDisk.Programs);
        Assert.False(_world.Restore());
        _world.Devices.IsSilent = (_, _) => false;
        _world.Look();
        _world.AssertUntouched();
    }

    [Fact]
    public void WhatWindowsDoesNotTakeIsToldAndNotNoted()
    {
        _world.Open();
        _world.Start();
        _world.Devices.Refuses = role => role == AppDeviceRole.Communications;
        _world.Choose("Headset");
        Assert.Equal((MixerDeviceKind.Chosen, MixerDeviceProblem.Refused), (_world.TheApp.Device!.Kind, _world.TheApp.DeviceProblem));
        var entry = Assert.Single(_world.Journal.OnDisk.Programs);
        Assert.Equal((new("", "Headset"), null), (entry.Multimedia!, entry.Communications));

        // It is told about once.
        _world.Look();
        Assert.Equal(MixerDeviceProblem.None, _world.TheApp.DeviceProblem);
    }

    [Fact]
    public void OnlyAConnectedDeviceIsChosen()
    {
        _world.Open();
        _world.Start();
        _world.Plug("Headset", isConnected: false);
        _world.Choose("Headset");
        Assert.Equal((0, MixerDeviceProblem.NotConnected), (_world.Devices.SetCount, _world.TheApp.DeviceProblem));
        Assert.Equal(0, _world.Journal.SaveCount);
    }

    [Fact]
    public void TheDeviceThatOthersHearIsNotChosen()
    {
        _world.Wish = new() { OthersDeviceId = "HEADSET" };
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        Assert.Equal((0, MixerDeviceProblem.ForOthers), (_world.Devices.SetCount, _world.TheApp.DeviceProblem));
        Assert.Equal(0, _world.Journal.SaveCount);
    }

    [Fact]
    public void AProgramStaysAsItIsWhileWindowsDoesNotSayAllThreeValues()
    {
        _world.Open();
        _world.Open(HelperFile, 2);
        _world.Start();
        _world.Choose("Headset");
        var noted = _world.Journal.OnDisk.Programs.Single(entry => entry.Program == AppFile);
        _world.SetOutside(AppFile, "Monitor", AppDeviceRole.Console);
        _world.Devices.IsSilent = (program, role) => program == AppFile && role == AppDeviceRole.Communications;
        _world.Look();
        Assert.Equal(noted, _world.Journal.OnDisk.Programs.Single(entry => entry.Program == AppFile));

        // The other program of the app is changed all the same.
        _world.Choose("Speakers");
        Assert.Equal(["Monitor", "Headset", "Headset"], _world.Devices[AppFile]);
        Assert.Equal(["Speakers", "Speakers", "Speakers"], _world.Devices[HelperFile]);
        Assert.Equal(MixerDeviceProblem.Refused, _world.Snapshot.Apps[0].DeviceProblem);

        Assert.False(_world.Restore());
        Assert.Equal(["Monitor", "Headset", "Headset"], _world.Devices[AppFile]);
        Assert.Equal(noted with { IsToPutBack = true }, Assert.Single(_world.Journal.OnDisk.Programs));

        _world.Devices.IsSilent = (_, _) => false;
        _world.Look();
        _world.AssertUntouched();
    }

    [Fact]
    public void WhatCouldNotBeWrittenIsNotNotedEither()
    {
        _world.Open();
        _world.Start();

        // Windows says nothing any more once the note is on the disk.
        _world.Devices.IsSilent = (_, _) => _world.Journal.OnDisk.Programs.Count > 0;
        _world.Choose("Headset");
        Assert.Equal((0, MixerDeviceProblem.Refused), (_world.Devices.SetCount, _world.TheApp.DeviceProblem));
        Assert.Empty(_world.Journal.OnDisk.Programs);

        // So this is the user's own choice.
        _world.SetOutside(AppFile, "Headset");
        Assert.True(_world.Restore());
        _world.AssertUntouched();
    }

    [Fact]
    public void WithoutANoteOnTheDiskNothingIsChanged()
    {
        _world.Open();
        _world.Start();
        _world.Journal.CanSave = false;
        _world.Choose("Headset");
        Assert.Equal((0, MixerDeviceProblem.NoJournal), (_world.Devices.SetCount, _world.TheApp.DeviceProblem));
        Assert.Empty(_world.Snapshot.DeviceChanges);

        _world.Crash();
        _world.Journal.CanSave = true;
        _world.Journal.CanLoad = false;
        _world.Start();
        _world.Choose("Headset");
        Assert.Equal((0, MixerDeviceProblem.NoJournal), (_world.Devices.SetCount, _world.TheApp.DeviceProblem));

        _world.Journal.CanLoad = true;
        _world.Choose("Headset");
        Assert.Equal((3, MixerDeviceProblem.None), (_world.Devices.SetCount, _world.TheApp.DeviceProblem));
    }

    [Fact]
    public void AChoiceInWindowsDuringTheSaveWins()
    {
        _world.Open();
        _world.Start();
        var isDue = true;
        _world.Journal.WhileSaving = () =>
        {
            if (isDue)
            {
                isDue = false;
                _world.SetOutside(AppFile, "Monitor");
            }
        };
        _world.Choose("Headset");
        Assert.Equal("Monitor", _world.TheApp.Device?.Id);
        _world.AssertUntouched();
    }

    [Fact]
    public void AProgramWithoutSoundIsPutBackWhenItNextHasSome()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Close(1);
        Assert.Equal((false, false), Flags());
        Assert.False(_world.Restore());
        Assert.Equal((false, true), Flags());

        // Also in a later run.
        _world.Quit();
        _world.Start();
        Assert.Equal((false, true), Flags());
        _world.Open();
        _world.AssertUntouched();
        Assert.Empty(_world.Snapshot.DeviceChanges);

        (bool, bool) Flags()
        {
            var change = Assert.Single(_world.Snapshot.DeviceChanges);
            return (change.IsRunning, change.IsToPutBack);
        }
    }

    [Fact]
    public void ADeviceThatIsNotConnectedGoesBackWhenItIs()
    {
        _world.SetOutside(AppFile, "Monitor");
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Plug("Monitor", isConnected: false);
        Assert.False(_world.Restore());
        Assert.True(Assert.Single(_world.Snapshot.DeviceChanges) is { IsRunning: true, IsToPutBack: true });
        _world.Plug("Monitor", isConnected: true);
        _world.AssertUntouched();
    }

    [Fact]
    public void ANewChoiceEndsTheWishToPutBack()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Devices.Refuses = _ => true;
        Assert.False(_world.Restore());
        _world.Devices.Refuses = _ => false;
        _world.Choose("Monitor");
        _world.Close(1);
        _world.Open();
        Assert.Equal("Monitor", _world.TheApp.Device?.Id);
        Assert.False(Assert.Single(_world.Snapshot.DeviceChanges).IsToPutBack);
    }

    [Fact]
    public void AChoiceThatWindowsRefusesLeavesTheWishToPutBack()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Devices.Refuses = _ => true;
        Assert.False(_world.Restore());
        _world.Choose("Monitor");
        Assert.Equal(MixerDeviceProblem.Refused, _world.TheApp.DeviceProblem);
        Assert.True(Assert.Single(_world.Journal.OnDisk.Programs).IsToPutBack);

        // Taken in part, it is the user's newer choice.
        _world.Devices.Refuses = role => role == AppDeviceRole.Communications;
        _world.Choose("Monitor");
        Assert.False(Assert.Single(_world.Journal.OnDisk.Programs).IsToPutBack);
    }

    [Fact]
    public void ARefusedChoiceDoesNotKeepTheOldDeviceFromComingBack()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Devices.Refuses = _ => true;
        Assert.False(_world.Restore());
        _world.Choose("Monitor");
        _world.Devices.Refuses = _ => false;
        _world.Close(1);
        _world.Open();
        _world.AssertUntouched();
    }

    [Fact]
    public void ItIsKnownWhetherWhatIsLeftForLaterIsOnTheDisk()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Close(1);
        Assert.True(_world.Snapshot.AreDeviceNotesSaved);
        _world.Journal.CanSave = false;
        Assert.False(_world.Restore());
        Assert.True(Assert.Single(_world.Snapshot.DeviceChanges).IsToPutBack);
        Assert.False(_world.Snapshot.AreDeviceNotesSaved);
        _world.Journal.CanSave = true;
        _world.Wait(6);
        Assert.True(_world.Snapshot.AreDeviceNotesSaved);
    }

    [Fact]
    public void BeforeUninstallingNothingIsPlannedForLater()
    {
        _world.Open();
        _world.Open(OtherFile, 2);
        _world.Start();
        _world.Choose("Headset");
        _world.Choose("Headset", "other.exe");
        _world.Close(2);
        Assert.False(_world.Restore(isLater: false));
        Assert.Equal(["", "", ""], _world.Devices[AppFile]);
        var left = Assert.Single(_world.Journal.OnDisk.Programs);
        Assert.Equal((OtherFile, false), (left.Program, left.IsToPutBack));
    }

    [Fact]
    public void WhatTheUserKeepsIsNotPutBack()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        Assert.True(_world.Keep(AppFile));
        Assert.Empty(_world.Journal.OnDisk.Programs);
        Assert.True(_world.Restore());
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[AppFile]);
    }

    [Fact]
    public void WhatCannotBeNotedAsKeptIsNotKept()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Close(1);
        Assert.False(_world.Restore());
        _world.Journal.CanSave = false;
        Assert.False(_world.Keep(AppFile));
        Assert.True(Assert.Single(_world.Snapshot.DeviceChanges).IsToPutBack);

        // So what is shown is also what the next start does.
        _world.Crash();
        _world.Journal.CanSave = true;
        _world.Start();
        Assert.True(Assert.Single(_world.Snapshot.DeviceChanges).IsToPutBack);
        Assert.True(_world.Keep(AppFile));
        _world.Open();
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[AppFile]);
    }

    [Fact]
    public void AnAppThatIsLeftAloneKeepsItsDevice()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Quit();
        _world.Wish = new() { Settings = new MixerSettings().With(App, app => app with { LeftAlone = true }) };
        _world.Start();
        _world.Choose("Monitor");
        Assert.Equal(["Headset", "Headset", "Headset"], _world.Devices[AppFile]);
        Assert.True(_world.Restore());
        _world.AssertUntouched();
    }

    [Fact]
    public void AnAppThatDoesNotFollowIsToldAbout()
    {
        _world.IsFollowing = false;
        var session = _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Wait(1.9);
        Assert.Null(_world.TheApp.StillOn);
        _world.Wait(0.2);
        Assert.Equal("Speakers", _world.TheApp.StillOn?.DeviceId);

        // Silence is no proof.
        _world.Windows.SetActive(session, false);
        Assert.Null(_world.TheApp.StillOn);
        _world.Windows.SetActive(session, true);
        Assert.NotNull(_world.TheApp.StillOn);

        // It is on the device that is the default.
        _world.Choose(null);
        _world.Wait(3);
        Assert.Null(_world.TheApp.StillOn);
    }

    [Fact]
    public void AnAppThatFollowsKeepsItsLevel()
    {
        _world.Wish = MixerWorld.Level(50);
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Wait(3);
        Assert.Null(_world.TheApp.StillOn);
        Assert.Equal(
            [("Headset", 0.5f, true), ("Speakers", 0.5f, false)],
            _world.Windows.Sessions.Select(session => (session.DeviceId, session.Volume, session.IsActive)).Order());
        _world.Quit();
        Assert.All(_world.Windows.Sessions, session => Assert.Equal(1, session.Volume));
    }

    [Fact]
    public void SessionsWithoutAClearProgramHaveNoDevice()
    {
        _world.Windows.Open(App, processId: null);
        _world.Windows.Open("call.exe", feedsMicrophone: true);
        _world.Start();
        _world.Choose("Headset");
        _world.Choose("Headset", "call.exe");
        Assert.Null(_world.TheApp.Device);
        Assert.Equal(0, _world.Devices.SetCount);
    }

    [Fact]
    public void AChoiceIsForgottenWithItsProgramIfNothingIsNoted()
    {
        _world.Open();
        _world.Start();
        _world.Devices.Refuses = _ => true;
        _world.Choose("Headset");
        _world.Wait(3);
        Assert.Equal(MixerDeviceProblem.Refused, _world.TheApp.DeviceProblem);
        _world.Close(1);
        _world.Open();
        Assert.Equal((MixerDeviceKind.Default, MixerDeviceProblem.None), (_world.TheApp.Device!.Kind, _world.TheApp.DeviceProblem));
    }

    [Fact]
    public void AProgramThatStartsRightAfterwardsKnowsNothingOfAnOldChoice()
    {
        _world.Open();
        _world.Start();
        _world.Plug("Headset", isConnected: false);
        _world.Choose("Headset");
        Assert.Equal(MixerDeviceProblem.NotConnected, _world.TheApp.DeviceProblem);
        _world.Close(1);

        // Now it is looked whether the app has moved.
        _world.Wait(DeviceMixer.MoveTime.TotalSeconds);
        _world.Open();
        Assert.Equal(MixerDeviceProblem.None, _world.TheApp.DeviceProblem);
    }

    [Fact]
    public void AProgramThatWasRemovedIsForgotten()
    {
        _world.Open();
        _world.Start();
        _world.Choose("Headset");
        _world.Quit();
        _world.IsProgramGone = true;
        _world.Start();
        Assert.Empty(_world.Journal.OnDisk.Programs);
    }

    [Fact]
    public void ACrashAnywhereLosesNothing()
    {
        for (var point = 1; ; point++)
        {
            var world = new DeviceWorld();
            world.SetOutside(AppFile, "Monitor", AppDeviceRole.Communications);
            world.Open();
            world.Open(HelperFile, 2);
            world.Start();
            world.CrashSoon(point);
            Action[] steps =
            [
                () => world.Choose("Headset"), () => world.Choose("Speakers"), () => world.Choose(null), () => world.Choose("Headset"), () => world.Restore(),
            ];
            foreach (var step in steps.TakeWhile(_ => world.IsRunning))
            {
                step();
            }

            var isThrough = world.IsRunning;
            world.CrashSoon(int.MaxValue);
            world.Quit();
            world.Start();
            Assert.True(world.Restore());
            world.AssertUntouched();
            if (isThrough)
            {
                Assert.InRange(point, 30, 200);
                return;
            }
        }
    }

    [Fact]
    public void WhateverHappensTheUsersChoicesAreThere()
    {
        for (var seed = 0; seed < 3000; seed++)
        {
            var random = new Random(seed);
            var world = new DeviceWorld();
            (string File, string Key)[] programs = [(AppFile, App), (HelperFile, App), (OtherFile, "other.exe")];

            // A device that is chosen both here and in Windows does not say who did it, so there are different ones for each. Windows' default is
            // chosen here in half of the worlds, and in Windows in the others.
            string[] outside = ["Monitor", "Projector", "Dock"];
            string[] here = ["Headset", "Speakers", "Television"];
            world.Devices.Connected.UnionWith(outside);
            world.Devices.Connected.UnionWith(here);
            world.Devices.IsShouting = seed % 3 == 0;
            try
            {
                for (var step = 0; step < 50; step++)
                {
                    var number = random.Next(programs.Length);
                    var (program, key) = programs[number];
                    var process = (uint)((number * 2) + random.Next(2));
                    var isOpen = world.Windows.Sessions.Any(session => session.ProcessId == process);
                    var isAtOnce = random.Next(3) > 0;
                    switch (random.Next(14))
                    {
                        case 0 or 1 or 2 when world.IsRunning:
                            if (random.Next(5) == 0)
                            {
                                // While the notes are saved.
                                var device = outside[random.Next(outside.Length)];
                                world.Journal.WhileSaving = () =>
                                {
                                    world.Journal.WhileSaving = () => { };
                                    world.SetOutside(program, device);
                                };
                            }

                            world.Choose(seed % 2 == 0 && random.Next(4) == 0 ? null : here[random.Next(here.Length)], key);
                            world.Journal.WhileSaving = () => { };
                            break;
                        case 3 or 4 when !isOpen:
                            world.Open(program, process, isAtOnce);
                            break;
                        case 5 when isOpen:
                            world.Close(process, isAtOnce);
                            break;
                        case 6 or 7:
                            var choice = seed % 2 == 1 && random.Next(3) == 0 ? "" : outside[random.Next(outside.Length)];
                            world.SetOutside(program, choice, random.Next(3) == 0 ? [AppDeviceRole.Console, AppDeviceRole.Multimedia] : []);
                            break;
                        case 8:
                            world.CrashSoon(random.Next(1, 16));
                            break;
                        case 9 when world.IsRunning:
                            if (random.Next(2) == 0)
                            {
                                world.Restore(isLater: random.Next(4) > 0);
                            }
                            else
                            {
                                world.Quit();
                            }

                            break;
                        case 10:
                            world.Journal.CanSave = random.Next(3) > 0;
                            world.Journal.CanLoad = random.Next(3) > 0;
                            break;
                        case 11:
                            // Now and then Windows refuses, or does not say what it has.
                            var (isSilent, isRefusing) = (random.Next(3) == 0, random.Next(3) == 0);
                            world.Devices.IsSilent = (_, _) => isSilent && random.Next(3) == 0;
                            world.Devices.Refuses = _ => isRefusing && random.Next(3) == 0;
                            break;
                        case 12:
                            var plugged = random.Next(2) == 0 ? outside[random.Next(outside.Length)] : here[random.Next(here.Length)];
                            world.Plug(plugged, !world.Devices.Connected.Contains(plugged));
                            break;
                        default:
                            world.Look();
                            world.Wait(random.Next(8));
                            break;
                    }

                    if (!world.IsRunning && random.Next(2) == 0)
                    {
                        world.Start();
                    }
                }

                world.CrashSoon(int.MaxValue);
                world.Journal.CanLoad = world.Journal.CanSave = true;
                world.Devices.IsSilent = (_, _) => false;
                world.Devices.Refuses = _ => false;
                if (random.Next(2) == 0)
                {
                    world.Crash();
                }

                if (!world.IsRunning)
                {
                    world.Start();
                }

                world.Restore();
                foreach (var device in outside)
                {
                    world.Plug(device, isConnected: true);
                }

                for (var number = 0; number < programs.Length; number++)
                {
                    world.Open(programs[number].File, (uint)(number * 2));
                }

                world.AssertUntouched();
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Seed {seed}: {exception.Message}\n{string.Join('\n', world.History)}", exception);
            }
        }
    }
}
