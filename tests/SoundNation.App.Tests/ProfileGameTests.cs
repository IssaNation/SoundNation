using System.Globalization;
using Avalonia.Headless.XUnit;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Tests;

/// <summary>
/// Profiles that go on and off with their games. What goes on or off by hand is in <see cref="ProfileControlTests"/>.
/// </summary>
public sealed class ProfileGameTests
{
    private const string A = @"C:\Games\A.exe";
    private const string B = @"C:\Games\B.exe";
    private const string Browser = @"C:\Programs\Browser.exe";

    private static readonly AudioDeviceChoice GameMicrophone = new() { DeviceId = "{game}", Name = "Other" };

    private static AppSettings WithProfiles { get; } = TestApp.SetUp with
    {
        Profiles = new()
        {
            Items =
            [
                new() { Id = "a", Name = "Secret A", Programs = ["a.exe"], OwnMicrophone = true, Parts = new() { Microphone = GameMicrophone } },
                new() { Id = "b", Name = "Secret B", Programs = ["b.exe"] },
                new() { Id = "none", Name = "Secret C" },
            ],
        },
    };

    [AvaloniaFact]
    public async Task AGameTurnsItsProfileOnAfterAMomentAndOffWhenItEnds()
    {
        using var app = await StartAsync();
        var game = Show(app, A, 1);
        Assert.Null(Active(app));
        Assert.True(app.Services.Profiles.IsSettling);

        app.Services.Profiles.Settle();
        Assert.Equal("a", Active(app));
        Assert.Null(app.Settings.Current.Profiles.Chosen);
        Assert.True(app.Services.Profiles is { IsSettling: false, IsChecking: true });

        app.Services.Profiles.Check();
        Assert.Equal("a", Active(app));

        app.Programs.End(game);
        app.Services.Profiles.Check();
        Assert.Null(Active(app));
        Assert.True(app.Services.Profiles is { IsSettling: false, IsChecking: false });
    }

    [AvaloniaFact]
    public async Task TheNextRunOfAGameIsAnotherOneAlsoWithTheSameProcessId()
    {
        using var app = await StartAsync();
        var game = Start(app, A, 1);
        app.Services.Profiles.Choose(null);

        app.Programs.End(game);
        Show(app, A, 1);
        app.Services.Profiles.Check();
        app.Services.Profiles.Settle();
        Assert.Equal("a", Active(app));
    }

    [AvaloniaFact]
    public async Task ItsOwnTimersDoThat()
    {
        using var app = await StartAsync();
        app.Services.Profiles.SettleTime = app.Services.Profiles.CheckTime = TimeSpan.FromMilliseconds(20);
        var game = Show(app, A, 1);
        await TestApp.WaitUntilAsync(() => Active(app) == "a");
        app.Programs.End(game);
        await TestApp.WaitUntilAsync(() => Active(app) is null && !app.Services.Profiles.IsChecking);
    }

    [AvaloniaFact]
    public async Task AGameThatIsLeftWithinTheMomentDoesNothing()
    {
        using var app = await StartAsync();
        var game = Show(app, A, 1);
        Show(app, Browser, 2);
        Assert.False(app.Services.Profiles.IsSettling);
        app.Services.Profiles.Settle();
        Assert.Null(Active(app));

        // Back again, with a whole new moment.
        app.Programs.Show(game);
        Assert.True(app.Services.Profiles.IsSettling);
        app.Services.Profiles.Settle();
        Assert.Equal("a", Active(app));
    }

    [AvaloniaFact]
    public async Task AGameThatIsLeftLaterKeepsItsProfile()
    {
        using var app = await StartAsync();
        var game = Start(app, A, 1);
        Show(app, Browser, 2);
        app.Services.Profiles.Settle();
        app.Services.Profiles.Check();
        Assert.Equal("a", Active(app));

        // Nothing to do when it comes back.
        app.Programs.Show(game);
        Assert.False(app.Services.Profiles.IsSettling);

        // And it may end behind another window.
        Show(app, Browser, 2);
        app.Programs.End(game);
        Assert.Equal("a", Active(app));
        app.Services.Profiles.Check();
        Assert.Null(Active(app));
    }

    [AvaloniaFact]
    public async Task AGameThatEndsWithinTheMomentDoesNothing()
    {
        using var app = await StartAsync();
        app.Programs.End(Show(app, A, 1));
        app.Services.Profiles.Settle();
        Assert.Null(Active(app));
        Assert.True(app.Services.Profiles is { IsSettling: false, IsChecking: false });
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASecondGameTakesOver(bool endsFirst)
    {
        using var app = await StartAsync();
        var first = Start(app, A, 1);
        var second = Start(app, B, 2);
        Assert.Equal("b", Active(app));

        app.Programs.End(endsFirst ? second : first);
        app.Services.Profiles.Check();

        // The first is no longer the game, unless it comes to the front again.
        Assert.Equal(endsFirst ? null : "b", Active(app));
        if (endsFirst)
        {
            app.Programs.Show(first);
            app.Services.Profiles.Settle();
            Assert.Equal("a", Active(app));
        }
    }

    [AvaloniaFact]
    public async Task IfAnotherGameIsInFrontWhenOneEndsItIsNextAtOnce()
    {
        using var app = await StartAsync();
        var first = Start(app, A, 1);
        var second = app.Programs.Run(B, 2);
        var active = new List<string?>();
        app.Services.Profiles.Changed += (_, _) => active.Add(Active(app));
        app.Programs.End(first);
        app.Programs.Show(second);
        app.Services.Profiles.Check();
        Assert.Equal(["b"], active);
        Assert.True(app.Services.Profiles is { IsSettling: false, IsChecking: true });
    }

    [AvaloniaFact]
    public async Task AGameThatStartsAgainGoesOnWithoutAChange()
    {
        using var app = await StartAsync();
        var game = Start(app, A, 1);
        var changes = 0;
        app.Services.Profiles.Changed += (_, _) => changes++;
        app.Programs.End(game);
        var again = Show(app, A, 5);
        app.Services.Profiles.Check();
        Assert.Equal((0, "a"), (changes, Active(app)));

        app.Services.Profiles.Settle();
        app.Programs.End(again);
        app.Services.Profiles.Check();
        Assert.Equal((1, null), (changes, Active(app)));
    }

    [AvaloniaFact]
    public async Task AnotherProgramWithTheIdOfTheGameIsNotTheGame()
    {
        using var app = await StartAsync();
        Start(app, A, 1);
        Show(app, Browser, 1);
        app.Services.Profiles.Check();
        Assert.Null(Active(app));
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("b")]
    [InlineData("none")]
    public async Task AChoiceByHandBeforeTheGameComesBackAfterIt(string? chosen)
    {
        using var app = await StartAsync();
        app.Services.Profiles.Choose(chosen);
        var game = Start(app, A, 1);
        Assert.Equal(("a", chosen), (Active(app), app.Settings.Current.Profiles.Chosen));
        app.Programs.End(game);
        app.Services.Profiles.Check();
        Assert.Equal(chosen, Active(app));
    }

    [AvaloniaTheory]
    [InlineData(null, true)]
    [InlineData("b", true)]
    [InlineData(null, false)]
    [InlineData("b", false)]
    public async Task AChoiceByHandCountsMoreUntilTheGameHasEnded(string? chosen, bool isOn)
    {
        using var app = await StartAsync();
        var game = Show(app, A, 1);
        if (isOn)
        {
            app.Services.Profiles.Settle();
        }

        app.Services.Profiles.Choose(chosen);
        Assert.False(app.Services.Profiles.IsSettling);
        Show(app, Browser, 2);
        app.Programs.Show(game);
        app.Services.Profiles.Settle();
        app.Services.Profiles.Check();
        Assert.Equal(chosen, Active(app));

        // The next time it is a new game.
        app.Programs.End(game);
        app.Services.Profiles.Check();
        Assert.Equal((chosen, false), (Active(app), app.Services.Profiles.IsChecking));
        Start(app, A, 3);
        Assert.Equal("a", Active(app));
    }

    [AvaloniaFact]
    public async Task AnotherGameStillTurnsItsProfileOnAfterAChoiceByHand()
    {
        using var app = await StartAsync();
        Start(app, A, 1);
        app.Services.Profiles.Choose("none");
        var second = Start(app, B, 2);
        Assert.Equal("b", Active(app));
        app.Programs.End(second);
        app.Services.Profiles.Check();
        Assert.Equal("none", Active(app));
    }

    [AvaloniaFact]
    public async Task TheGamesOwnProfileChosenByHandStaysAfterIt()
    {
        using var app = await StartAsync();
        var game = Start(app, A, 1);
        app.Services.Profiles.Choose(null);
        app.Services.Profiles.Choose("a");

        // It is the game again, also for the time after another one.
        Assert.True(app.Services.Profiles.IsChecking);
        app.Programs.End(game);
        app.Services.Profiles.Check();
        Assert.Equal("a", Active(app));
        Assert.False(app.Services.Profiles.IsChecking);
    }

    [AvaloniaFact]
    public async Task WithoutItsProfileAGameThatRunsIsOver()
    {
        using var app = await StartAsync();
        app.Services.Profiles.Choose("none");
        Start(app, A, 1);
        app.Services.Profiles.Delete("a");
        Assert.Equal("none", Active(app));
        Assert.False(app.Services.Profiles.IsChecking);
        app.Services.Profiles.Settle();
        Assert.Equal("none", Active(app));
    }

    [AvaloniaFact]
    public async Task ProgramsThatAreRemovedAndAddedCountAtOnce()
    {
        using var app = await StartAsync();
        Start(app, A, 1);
        app.Services.Profiles.SetPrograms("a", []);
        Assert.Null(Active(app));

        // It is in front.
        app.Services.Profiles.SetPrograms("none", ["a.exe"]);
        Assert.True(app.Services.Profiles.IsSettling);
        app.Services.Profiles.Settle();
        Assert.Equal("none", Active(app));

        // To another profile, while it runs.
        app.Services.Profiles.SetPrograms("b", ["a.exe"]);
        Assert.Equal("b", Active(app));
    }

    [AvaloniaFact]
    public async Task AProfileForAGameThatRunsGoesOnWhenItIsInFront()
    {
        using var app = await StartAsync();
        var game = Show(app, @"C:\Games\New.exe", 1);
        Show(app, @"C:\Programs\SoundNation.exe", 2);
        var id = app.Services.Profiles.Create("New", "new.exe");
        Assert.False(app.Services.Profiles.IsSettling);
        app.Programs.Show(game);
        app.Services.Profiles.Settle();
        Assert.Equal(id, Active(app));
    }

    [AvaloniaFact]
    public async Task TheWindowInFrontIsOnlyLookedAtWhileAProfileHasAProgram()
    {
        using var app = new TestApp();
        await app.StartAsync();
        Assert.False(app.Programs.IsWatched);
        var id = app.Services.Profiles.Create("New");
        Assert.False(app.Programs.IsWatched);
        app.Services.Profiles.SetPrograms(id, ["a.exe"]);
        Assert.True(app.Programs.IsWatched);
        app.Services.Profiles.Delete(id);
        Assert.False(app.Programs.IsWatched);
        Assert.Equal(0, app.Programs.Snapshots);
    }

    [AvaloniaFact]
    public async Task NothingGoesOnBeforeTheSetupIsDone()
    {
        using var app = await StartAsync(WithProfiles with { Setup = new() });
        Assert.False(app.Programs.IsWatched);
        Show(app, A, 1);
        app.Services.Profiles.Settle();
        Assert.Null(Active(app));

        app.Settings.Save(settings => settings with { Setup = settings.Setup with { Completed = true } });
        Assert.True(app.Services.Profiles.IsSettling);
        app.Services.Profiles.Settle();
        Assert.Equal("a", Active(app));
    }

    [AvaloniaFact]
    public async Task WhileTheSetupTriesDevicesNothingGoesOnOrOff()
    {
        using var app = await StartAsync();
        app.Services.Audio.Trial = new();
        var game = Start(app, A, 1);
        Assert.Null(Active(app));
        Assert.True(app.Services.Profiles.IsSettling);
        app.Services.Audio.Trial = null;
        app.Services.Profiles.Settle();
        Assert.Equal("a", Active(app));

        app.Services.Audio.Trial = new();
        app.Programs.End(game);
        app.Services.Profiles.Check();
        Assert.Equal(("a", true), (Active(app), app.Services.Profiles.IsChecking));
        app.Services.Audio.Trial = null;
        app.Services.Profiles.Check();
        Assert.Null(Active(app));
    }

    [AvaloniaFact]
    public async Task AStartWithoutTheGameNeverUsesItsProfile()
    {
        var on = ProfileSwitch.To(WithProfiles, "a");
        Assert.Equal(GameMicrophone, on.Audio.Microphone);
        using var app = new TestApp(on);
        Assert.Null(app.Services.Profiles.Active);
        Assert.Equal(TestApp.Microphone.Id, app.Settings.Current.Audio.Microphone?.DeviceId);
        Assert.Equal(1, app.Programs.Snapshots);

        app.Services.Profiles.SettleTime = TimeSpan.FromHours(1);
        await app.StartAsync();
        Assert.Null(app.Services.Profiles.Active);
        Assert.False(app.Services.Profiles.IsChecking);
        Assert.Single(app.Engine.Calls, call => call.StartsWith("Configure", StringComparison.Ordinal));
        Assert.Contains(app.LogLines, line => line.Contains("Everyday is on now, at the start", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task AStartWithTheGameGoesOnWithIt()
    {
        var programs = new FakePrograms();
        var game = programs.Run(A, 1);
        using var app = await StartAsync(ProfileSwitch.To(WithProfiles, "a"), programs);
        Assert.Equal(("a", true, false), (Active(app), app.Services.Profiles.IsChecking, app.Services.Profiles.IsSettling));

        programs.End(game);
        app.Services.Profiles.Check();
        Assert.Null(Active(app));
        Assert.Equal(TestApp.Microphone.Id, app.Settings.Current.Audio.Microphone?.DeviceId);
    }

    [AvaloniaFact]
    public async Task AStartWithTheProfileTheUserChoseLooksAtNoProcess()
    {
        using var app = await StartAsync(ProfileSwitch.Choose(WithProfiles, "a"));
        Assert.Equal(("a", 0), (Active(app), app.Programs.Snapshots));
    }

    [AvaloniaTheory]
    [InlineData("gone", null, null)]
    [InlineData("gone", "b", "b")]
    [InlineData("gone", "gone", null)]
    [InlineData("a", "gone", null)]
    public async Task AStartWithAProfileThatNoLongerExists(string active, string? chosen, string? expected)
    {
        using var app = await StartAsync(WithProfiles with { Profiles = WithProfiles.Profiles with { Active = active, Chosen = chosen } });
        Assert.Equal((expected, expected), (Active(app), app.Settings.Current.Profiles.Active));
        Start(app, A, 1);
        Assert.Equal("a", Active(app));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuittingSwitchesNothing(bool isOn)
    {
        using var app = await StartAsync();
        var game = Show(app, A, 1);
        if (isOn)
        {
            app.Services.Profiles.Settle();
        }

        app.Quit();
        Assert.False(app.Programs.IsWatched);
        app.Programs.End(game);
        app.Services.Profiles.Settle();
        app.Services.Profiles.Check();
        Assert.True(app.Services.Profiles is { IsSettling: false, IsChecking: false });
        Assert.Equal(isOn ? "a" : null, app.Store.Stored.Profiles.Active);

        // The next start does.
        using var next = await StartAsync(app.Store.Stored);
        Assert.Null(Active(next));
    }

    [AvaloniaFact]
    public async Task TheLogSaysWhyAndNamesNobody()
    {
        using var app = await StartAsync();
        var game = Start(app, A, 1);
        app.Programs.End(game);
        app.Services.Profiles.Check();
        app.Services.Profiles.Choose("none");
        app.Services.Profiles.Choose("none");
        app.Services.Profiles.Delete("none");

        var lines = app.LogLines.Where(line => line.Contains("is on now", StringComparison.Ordinal)).Select(line => line[(line.IndexOf(" on now, ", StringComparison.Ordinal) + 9)..]);
        Assert.Equal(
            ["because a game came to the front.", "because the game has ended.", "by hand.", "because the profile before was deleted."], lines);
        Assert.DoesNotContain(app.LogLines, line => line.Contains("Secret", StringComparison.Ordinal) || line.Contains("a.exe", StringComparison.OrdinalIgnoreCase));
    }

    // The model says it in the words of the user: which profile is on after each thing that happens.
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public async Task ManyThingsInAnyOrderGiveWhatTheModelSays(int seed)
    {
        var random = new Random(seed);
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        var paths = new[] { A, B, Browser };
        var running = new List<ProgramProcess>();
        var owners = new Dictionary<string, string?> { [A] = "a", [B] = "b", [Browser] = null };
        var overruled = new OrderedDictionary<ProgramProcess, string>();
        ProgramProcess? front = null;
        ProgramProcess? game = null;
        string? chosen = null;
        string? active = null;
        var steps = new List<string>();
        for (var step = 0; step < 1500; step++)
        {
            switch (random.Next(9))
            {
                case 0 or 1 when running.Count > 0:
                    front = random.Next(5) == 0 ? null : running[random.Next(running.Count)];
                    app.Programs.Show(front);
                    steps.Add($"show {front}");
                    break;
                case 2 when running.Count < 6:
                    // Windows gives the ID of a process that has ended to another one.
                    var id = Enumerable.Range(1, 6).Select(number => (uint)number).First(number => running.TrueForAll(process => process.Id != number));
                    running.Add(app.Programs.Run(paths[random.Next(paths.Length)], id));
                    steps.Add($"run {running[^1]}");
                    break;
                case 3 when running.Count > 0:
                    var ended = running[random.Next(running.Count)];
                    running.Remove(ended);
                    front = front == ended ? null : front;
                    app.Programs.End(ended);
                    steps.Add($"end {ended}");
                    break;
                case 4 or 5:
                    profiles.Settle();
                    steps.Add("settle");
                    if (CanBegin(front))
                    {
                        (game, active) = (front, owners[front!.Path]);
                    }

                    break;
                case 6:
                    profiles.Check();
                    steps.Add("check");
                    foreach (var process in overruled.Keys.Where(process => !running.Contains(process)).ToList())
                    {
                        overruled.Remove(process);
                    }

                    if (game is not null && !running.Contains(game))
                    {
                        End();
                    }

                    break;
                case 7:
                    var before = game;
                    chosen = new[] { null, "a", "b", "none" }[random.Next(4)];
                    var pending = CanBegin(front) ? front : null;
                    profiles.Choose(chosen);
                    steps.Add($"choose {chosen}");
                    active = chosen;
                    foreach (var process in new[] { game, pending })
                    {
                        if (process is not null && owners[process.Path] != chosen)
                        {
                            overruled.TryAdd(process, owners[process.Path]!);
                        }
                    }

                    if (game is not null && overruled.ContainsKey(game))
                    {
                        game = null;
                    }

                    game ??= overruled.FirstOrDefault(pair => pair.Value == chosen).Key;
                    foreach (var process in overruled.Where(pair => pair.Value == chosen).Select(pair => pair.Key).ToList())
                    {
                        overruled.Remove(process);
                    }

                    break;
                case 8 when random.Next(4) == 0:
                    // A program goes to another profile, or to none.
                    var path = paths[random.Next(paths.Length)];
                    var owner = new[] { null, "a", "b", "none" }[random.Next(4)];
                    var key = Path.GetFileName(path).ToLowerInvariant();
                    steps.Add($"give {key} to {owner}");
                    if (owner is not null)
                    {
                        profiles.SetPrograms(owner, [.. profiles.All.Single(profile => profile.Id == owner).Programs.Append(key).Distinct()]);
                    }
                    else if (owners[path] is { } old)
                    {
                        profiles.SetPrograms(old, profiles.All.Single(profile => profile.Id == old).Programs.Remove(key));
                    }

                    owners[path] = owner;
                    foreach (var process in overruled.Where(pair => owners[pair.Key.Path] != pair.Value).Select(pair => pair.Key).ToList())
                    {
                        overruled.Remove(process);
                    }

                    if (game is not null && owners[game.Path] is { } now)
                    {
                        active = now;
                    }
                    else if (game is not null)
                    {
                        End();
                    }

                    break;
            }

            var history = string.Join(", ", steps.TakeLast(12));
            Assert.True(active == Active(app), string.Create(CultureInfo.InvariantCulture, $"Step {step}: {active} expected, {Active(app)} is on. {history}"));
            Assert.True(chosen == app.Settings.Current.Profiles.Chosen, history);
            Assert.True(CanBegin(front) == profiles.IsSettling, $"Step {step}: {history}");
            Assert.True((game is not null || overruled.Count > 0) == profiles.IsChecking, $"Step {step}: {history}");
            Assert.Equal(owners.Values.Any(owner => owner is not null), app.Programs.IsWatched);
        }

        bool CanBegin(ProgramProcess? process) => process is not null && process != game && owners[process.Path] is not null && !overruled.ContainsKey(process);

        void End()
        {
            game = null;
            (game, active) = CanBegin(front) ? (front, owners[front!.Path]) : (null, chosen);
        }
    }

    private static string? Active(TestApp app) => app.Services.Profiles.Active?.Id;

    // The tests say when time has passed.
    private static async Task<TestApp> StartAsync(AppSettings? settings = null, FakePrograms? programs = null)
    {
        var app = new TestApp(settings ?? WithProfiles, programs: programs);
        app.Services.Profiles.SettleTime = app.Services.Profiles.CheckTime = TimeSpan.FromHours(1);
        await app.StartAsync();
        return app;
    }

    private static ProgramProcess Show(TestApp app, string path, uint id)
    {
        var process = app.Programs.Run(path, id);
        app.Programs.Show(process);
        return process;
    }

    private static ProgramProcess Start(TestApp app, string path, uint id)
    {
        var process = Show(app, path, id);
        app.Services.Profiles.Settle();
        return process;
    }
}
