using SoundNation.Core.Mixer;
using static SoundNation.Core.Tests.Mixer.MixerWorld;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>
/// SoundNation crashes before and after each single thing that it writes, and everything has to go back afterwards.
/// </summary>
public class MixerCrashTests
{
    private static readonly Dictionary<string, Action<MixerWorld>> Stories = new()
    {
        ["a fader moves"] = world =>
        {
            world.Open();
            world.Start(new());
            world.Move(Level(50));
            world.Wait(0.02);
            world.Move(Level(40));
            world.Wait(0.1);
            world.Move(Level(60));
            world.Settle();
            world.Move(Level(20));
            world.Settle();
        },
        ["everything is muted and comes back"] = world =>
        {
            world.Open();
            world.Start(Level(50));
            world.Wait(1);
            world.Move(Level(50) with { IsAllMuted = true });
            world.Wait(1);
            world.Move(Level(50));
            world.Settle();
        },
        ["a fader goes back to 100 %"] = world =>
        {
            world.Open();
            world.Start(Level(50, isMuted: true));
            world.Settle();
            world.Move(new());
            world.Settle();
        },
        ["the app ends and starts again"] = world =>
        {
            world.Start(Level(50, isMuted: true));
            var app = world.Open();
            world.Wait(1);
            world.Close(app);
            world.Wait(1);
            app = world.Open();
            world.Settle();
            world.Close(app);
            world.Settle();
            world.Open();
            world.Settle();
        },
        ["the app goes on with a new stream"] = world =>
        {
            world.Start(Level(50));
            var app = world.Open();
            world.Settle();
            world.Close(app);
            world.Open();
            world.Wait(1);
        },
        ["one of two processes ends"] = world =>
        {
            world.Start(Level(50, isMuted: true));
            var first = world.Open();
            var second = world.Open();
            world.Wait(1);
            world.Close(first);
            world.Settle();
            world.Move(Level(30));
            world.Settle();
            world.Close(second);
            world.Settle();
        },
        ["the user changes it elsewhere"] = world =>
        {
            var app = world.Open();
            world.Start(Level(50));
            world.Wait(1);
            world.SetOutside(app, volume: 0.9f);
            world.Wait(1);
            world.Move(Level(25));
            world.Settle();
            world.SetOutside(app, isMuted: false);
            world.Move(Level(25, isMuted: true));
            world.Settle();
            world.SetOutside(app, volume: 0.7f);
            world.Settle();
        },
        ["the device is unplugged and comes back"] = world =>
        {
            world.Open();
            world.Start(Level(50, isMuted: true));
            world.Wait(1);
            world.Windows.Unplug("Speakers");
            world.Settle();
            world.Open();
            world.Settle();
        },
        ["everything is restored"] = world =>
        {
            world.Open();
            world.Open("other.exe");
            world.Start(new() { Settings = new MixerSettings().With(MixerChannel.Other, new(30, IsMuted: true)) });
            world.Wait(1);
            if (world.IsRunning)
            {
                world.Restore();
            }

            world.Settle();
        },
        ["SoundNation quits"] = world =>
        {
            var ended = world.Open();
            world.Open("other.exe");
            world.Start(new() { Settings = new MixerSettings().With(MixerChannel.Other, new(30, IsMuted: true)) });
            world.Wait(1);
            world.Close(ended);
            world.Quit();
            world.Settle();
        },
    };

    // What happens between the crash and the next start.
    private static readonly Dictionary<string, Action<MixerWorld>> Breaks = new()
    {
        ["at once"] = _ => { },
        ["later"] = world => world.Settle(),
        ["the apps restart"] = Restart,
        ["the apps restart later"] = world =>
        {
            world.Settle();
            Restart(world);
        },
        ["the apps end"] = world =>
        {
            foreach (var session in world.Windows.Sessions)
            {
                world.Close(session);
            }
        },
        ["the user changes it"] = world =>
        {
            foreach (var session in world.Windows.Sessions)
            {
                world.SetOutside(session, volume: 0.95f);
            }
        },
    };

    public static TheoryData<string> StoryNames => [.. Stories.Keys];

    [Theory]
    [MemberData(nameof(StoryNames))]
    public void EverythingGoesBackAfterACrashAnywhere(string story)
    {
        foreach (var (name, pause) in Breaks)
        {
            var point = 1;
            for (; Crash(story, point, pause) is { } world; point++)
            {
                Recover(world, $"point {point}, {name}", isPowerLost: false);

                // The next start with the same faders, which are given back when it quits.
                world = Crash(story, point, pause)!;
                world.Start();
                OpenAll(world);
                world.Settle();
                world.Quit();
                world.Settle();
                world.AssertUntouched();
                world.Start(new());
                world.Settle();
                Check(world, $"point {point}, {name}, same faders", isPowerLost: false);
            }

            Assert.True(point > 4, "The story does nothing.");
        }
    }

    [Theory]
    [MemberData(nameof(StoryNames))]
    public void EverythingGoesBackAfterASecondCrashDuringTheRepair(string story)
    {
        for (var first = 1; Crash(story, first, Restart) is not null; first++)
        {
            var isThrough = false;
            for (var second = 1; !isThrough; second++)
            {
                var world = Crash(story, first, Restart)!;
                isThrough = !world.CrashAt(second, () =>
                {
                    world.Start(Level(70));
                    world.Wait(1);
                    world.Move(new());
                    world.Settle();
                });
                world.Crash();
                Recover(world, $"points {first} and {second}", isPowerLost: false);
            }
        }
    }

    [Theory]
    [MemberData(nameof(StoryNames))]
    public void EverythingGoesBackAfterAPowerCut(string story)
    {
        // Not while it quits: it does not wait for Windows to store what it gave back.
        for (var point = 1; Crash(story, point, world => world.LosePower()) is { } world; point++)
        {
            if (story != "SoundNation quits")
            {
                Recover(world, $"point {point}", isPowerLost: true);
            }
        }
    }

    private static void Restart(MixerWorld world)
    {
        foreach (var session in world.Windows.Sessions)
        {
            world.Close(session);
            world.Open(session.Key);
        }
    }

    // Plays the story until the crash. Nothing if it ends before.
    private static MixerWorld? Crash(string story, int point, Action<MixerWorld> pause)
    {
        var world = new MixerWorld();
        world.Remember(0.8f, isMuted: false);
        var hasCrashed = world.CrashAt(point, () => Stories[story](world));
        world.Crash();
        pause(world);
        return hasCrashed ? world : null;
    }

    // With faders that change nothing, all has to be as it was, and nothing has to be left in the journal.
    private static void Recover(MixerWorld world, string where, bool isPowerLost)
    {
        world.Start(new());
        OpenAll(world);
        world.Settle();
        Check(world, where, isPowerLost);
    }

    // What does not run is put back when it starts.
    private static void OpenAll(MixerWorld world)
    {
        foreach (var program in new[] { App, "other.exe" })
        {
            if (world.Windows.Sessions.All(session => session.Key != program))
            {
                world.Open(program);
            }
        }
    }

    private static void Check(MixerWorld world, string where, bool isPowerLost)
    {
        try
        {
            world.AssertUntouched(isPowerLost);
            Assert.Empty(world.Journal.OnDisk.Entries);
        }
        catch (Exception exception) when (exception is Xunit.Sdk.IAssertionException)
        {
            throw new InvalidOperationException($"After a crash at {where}: {exception.Message}");
        }
    }
}
