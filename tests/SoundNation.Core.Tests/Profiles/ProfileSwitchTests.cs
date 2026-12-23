using System.Collections.Immutable;
using System.Text.Json;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Profiles;

public sealed class ProfileSwitchTests
{
    private const string Discord = "discord.exe";
    private const string Spotify = "spotify.exe";

    [Fact]
    public void ANewProfileBeginsAsEverydayIs()
    {
        var everyday = Fader(new(), 40);
        var on = ProfileSwitch.To(Add(everyday, "a", ProfilePart.Volumes), "a");

        Assert.Equal(40, on.Mixer[MixerChannel.Chat].Percent);
        Assert.Equal("a", on.Profiles.Active);
        Assert.Null(on.Profiles.Chosen);
    }

    [Fact]
    public void WhatIsChangedWhileItIsOnIsItsOwnAndEverydayComesBack()
    {
        var settings = Fader(Add(Fader(new(), 40), "a", ProfilePart.Volumes), 50);
        settings = Fader(ProfileSwitch.To(settings, "a"), 70);
        settings = ProfileSwitch.To(settings, null);
        Assert.Equal(50, settings.Mixer[MixerChannel.Chat].Percent);
        Assert.Equal(new(), settings.Profiles.Usual);

        settings = ProfileSwitch.To(Fader(settings, 10), "a");
        Assert.Equal(70, settings.Mixer[MixerChannel.Chat].Percent);
        Assert.Equal(10, ProfileSwitch.To(settings, null).Mixer[MixerChannel.Chat].Percent);
    }

    [Fact]
    public void APartThatIsNotItsOwnIsChangedForEveryday()
    {
        var settings = ProfileSwitch.To(Add(new(), "a", ProfilePart.Voice), "a");
        settings = ProfileSwitch.To(Fader(settings, 70), null);
        Assert.Equal(70, settings.Mixer[MixerChannel.Chat].Percent);
    }

    [Fact]
    public void AnAppThatWasLeftAsItIsFollowsEveryday()
    {
        var settings = App(ProfileSwitch.To(Add(new(), "a", ProfilePart.Volumes), "a"), Discord, app => app.With(new MixLevel(30, IsMuted: false)));
        settings = App(ProfileSwitch.To(settings, null), Spotify, app => app.With(new MixLevel(60, IsMuted: false)));
        Assert.Equal(MixLevel.Neutral, settings.Mixer.App(Discord).Mix);

        settings = ProfileSwitch.To(settings, "a");
        Assert.Equal((30, 60), (settings.Mixer.App(Discord).Mix.Percent, settings.Mixer.App(Spotify).Mix.Percent));

        // Also one that is louder in the profile than in Everyday, up to where nothing is chosen for it.
        settings = App(settings, Spotify, app => app.With(MixLevel.Neutral));
        settings = ProfileSwitch.To(ProfileSwitch.To(settings, null), "a");
        Assert.Equal(MixLevel.Neutral, settings.Mixer.App(Spotify).Mix);
        Assert.Equal(60, ProfileSwitch.To(settings, null).Mixer.App(Spotify).Mix.Percent);
    }

    [Fact]
    public void WhichChannelAnAppIsInAndThatItIsLeftAloneAreTheSameInAllProfiles()
    {
        var settings = App(ProfileSwitch.To(Add(new(), "a", ProfilePart.Volumes), "a"), Discord, app => app.With(new MixLevel(30, IsMuted: true)) with { Channel = MixerChannel.Media });
        settings = App(ProfileSwitch.To(settings, null), Discord, app => app with { LeftAlone = true });
        Assert.Equal((MixerChannel.Media, MixLevel.Neutral), (settings.Mixer.App(Discord).Channel, settings.Mixer.App(Discord).Mix));

        var app = ProfileSwitch.To(settings, "a").Mixer.App(Discord);
        Assert.Equal((MixerChannel.Media, true, new MixLevel(30, IsMuted: true)), (app.Channel, app.IsLeftAlone, app.Mix));
    }

    [Fact]
    public void ANewMicrophoneIsMutedForSomebodyWhoHadNone()
    {
        var settings = Unmuted(Add(new(), "a", ProfilePart.Microphone));
        settings = ProfileSwitch.To(settings, "a");
        Assert.False(settings.Audio.MicrophoneMix.Muted);
        settings = ProfileSwitch.To(Microphone(settings, "headset"), null);
        Assert.Null(settings.Audio.Microphone);
        Assert.False(settings.Audio.MicrophoneMix.Muted);

        settings = ProfileSwitch.To(settings, "a");
        Assert.Equal("headset", settings.Audio.Microphone?.DeviceId);
        Assert.True(settings.Audio.MicrophoneMix.Muted);
    }

    [Fact]
    public void AnotherMicrophoneLeavesTheMuteAsItIs()
    {
        var settings = Microphone(ProfileSwitch.To(Unmuted(Microphone(Add(new(), "a", ProfilePart.Microphone), "desk")), "a"), "headset");
        settings = ProfileSwitch.To(settings, null);
        Assert.Equal(("desk", false), (settings.Audio.Microphone?.DeviceId, settings.Audio.MicrophoneMix.Muted));
    }

    [Fact]
    public void AProfileHasOnlyWhetherTheVoiceChangerIsOnAndWhichVoice()
    {
        var tunings = ImmutableDictionary<string, VoiceTuningSettings>.Empty.Add("anna", new() { Pitch = 3 });
        var settings = Changer(new() { Audio = new() { Changer = new() { Voice = "anna", Engine = "E", KeepReady = true, Tunings = tunings } } }, isOn: false);
        settings = ProfileSwitch.To(Add(settings, "a", ProfilePart.Changer), "a");
        settings = settings with { Audio = settings.Audio with { Changer = new() { On = true, Voice = "bob", Engine = "F", ShortDelay = true, Tunings = tunings.SetItem("anna", new() { Pitch = 5 }) } } };

        settings = ProfileSwitch.To(settings, null);

        Assert.Equal(new VoiceChangerSettings { On = true, Voice = "bob" }, settings.Profiles.Find("a")!.Parts.Changer);
        var everyday = settings.Audio.Changer;
        Assert.Equal((false, "anna", "F", true, false, 5), (everyday.IsOn, everyday.Voice, everyday.Engine, everyday.HasShortDelay, everyday.KeepsReady, everyday.Tunings["anna"].Pitch));
        Assert.Equal((true, "bob", "F"), (ProfileSwitch.To(settings, "a").Audio.Changer.IsOn, ProfileSwitch.To(settings, "a").Audio.Changer.Voice, settings.Audio.Changer.Engine));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, false, false)] // the microphone's own switch is off
    public void TheRealVoiceIsMutedWhereTheChangedOneWas(bool wasOn, bool isOn, bool hasMicrophone, bool isMuted)
    {
        var before = Changer(Unmuted(Microphone(new(), "desk")), wasOn);
        before = before with { Audio = before.Audio with { VoiceSource = hasMicrophone ? VoiceSourceChoice.Microphone : VoiceSourceChoice.None } };
        var after = Changer(before, isOn);

        Assert.Equal(isMuted, ProfileSwitch.BringsRealVoice(before, after));
        Assert.Equal(isMuted, ProfileSwitch.MuteIfReal(before, after).Audio.MicrophoneMix.Muted);

        // The same microphone as before is no reason.
        Assert.Same(after, ProfileSwitch.MuteIfAnother(before, after));
    }

    [Fact]
    public void NoMicrophoneAndAllSoundsAreChoicesToo()
    {
        var settings = Microphone(new() { Window = new() { LastBoard = "board" } }, "desk");
        settings = ProfileSwitch.To(Add(settings, "a", ProfilePart.Microphone, ProfilePart.Board), "a");
        settings = Microphone(settings, null) with { Window = new() };
        settings = ProfileSwitch.To(settings, null);
        Assert.Equal(("desk", "board"), (settings.Audio.Microphone?.DeviceId, settings.Window.LastBoard));

        settings = ProfileSwitch.To(settings, "a");
        Assert.Equal((null, null), (settings.Audio.Microphone, settings.Window.LastBoard));
    }

    [Fact]
    public void APartCanBeGivenBackAndComesAgain()
    {
        var settings = Fader(ProfileSwitch.To(Add(Fader(new(), 40), "a", ProfilePart.Volumes), "a"), 70);
        settings = ProfileSwitch.SetOwn(settings, "a", ProfilePart.Volumes, isOwn: false);
        Assert.Equal(("a", 40), (settings.Profiles.Active, settings.Mixer[MixerChannel.Chat].Percent));

        settings = ProfileSwitch.SetOwn(settings, "a", ProfilePart.Volumes, isOwn: true);
        Assert.Equal(("a", 70), (settings.Profiles.Active, settings.Mixer[MixerChannel.Chat].Percent));
        Assert.Equal(40, ProfileSwitch.To(settings, null).Mixer[MixerChannel.Chat].Percent);
    }

    [Fact]
    public void AfterDeletingTheProfileThatIsOnTheChosenOneGoesOn()
    {
        var settings = Fader(ProfileSwitch.Choose(Add(Add(Fader(new(), 40), "a", ProfilePart.Volumes), "b", ProfilePart.Volumes), "a"), 50);
        settings = Fader(ProfileSwitch.To(settings, "b"), 60);

        var withoutB = ProfileSwitch.Remove(settings, "b");
        Assert.Equal(("a", "a", 50), (withoutB.Profiles.Active, withoutB.Profiles.Chosen, withoutB.Mixer[MixerChannel.Chat].Percent));

        var withoutA = ProfileSwitch.Remove(settings, "a");
        Assert.Equal(("b", null, 60), (withoutA.Profiles.Active, withoutA.Profiles.Chosen, withoutA.Mixer[MixerChannel.Chat].Percent));

        var empty = ProfileSwitch.Remove(withoutB, "a");
        Assert.Equal((null, null, 40), (empty.Profiles.Active, empty.Profiles.Chosen, empty.Mixer[MixerChannel.Chat].Percent));
        Assert.Empty(empty.Profiles.Items);
    }

    [Fact]
    public void AProgramHasOneProfile()
    {
        var settings = ProfileSwitch.Add(new(), new() { Id = "a", Programs = ["Game.exe", "other.exe"] });
        settings = ProfileSwitch.Add(settings, new() { Id = "b", Programs = ["GAME.EXE"] });
        Assert.Equal(["other.exe"], settings.Profiles.Find("a")!.Programs);
        Assert.Equal(["game.exe"], settings.Profiles.Find("b")!.Programs);
        Assert.Equal("b", settings.Profiles.FindByProgram("game.exe")?.Id);

        settings = ProfileSwitch.SetPrograms(settings, "a", ["game.exe", "Third.exe", "third.exe"]);
        Assert.Equal(["game.exe", "third.exe"], settings.Profiles.Find("a")!.Programs);
        Assert.Empty(settings.Profiles.Find("b")!.Programs);
        Assert.Same(settings, ProfileSwitch.SetPrograms(settings, "nobody", ["game.exe"]));
    }

    [Fact]
    public void HowToShowAProgramIsKnownAsLongAsAProfileHasIt()
    {
        var program = new RunningProgram("Game.exe", "The Game", "C:\\Games\\Game.exe", IsLikelyGame: true);
        Assert.Empty(ProfileSwitch.Describe(new(), program).Profiles.Programs);

        var settings = ProfileSwitch.Describe(ProfileSwitch.Add(new(), new() { Id = "a", Programs = ["game.exe"] }), program);
        settings = ProfileSwitch.Add(settings, new() { Id = "b", Programs = ["game.exe"] });
        settings = JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings), SettingsJsonContext.Default.AppSettings)!;
        Assert.Equal(("The Game", program.Path), (settings.Profiles.Programs["game.exe"].Name, settings.Profiles.Programs["game.exe"].Path));

        Assert.Empty(ProfileSwitch.Remove(settings, "b").Profiles.Programs);
        Assert.Empty(ProfileSwitch.SetPrograms(settings, "b", []).Profiles.Programs);
    }

    [Theory]
    [InlineData("""{ "profiles": null }""")]
    [InlineData("""{ "profiles": { "programs": null, "items": [ { "id": "a", "programs": [ "x.exe" ] } ] } }""")]
    [InlineData("""{ "profiles": { "programs": { "x.exe": null }, "items": [ { "id": "a", "programs": [ "x.exe" ] } ] } }""")]
    [InlineData("""{ "profiles": { "items": null, "usual": null, "active": "gone", "chosen": "gone" } }""")]
    [InlineData("""{ "profiles": { "items": [ null, {}, { "id": "a", "programs": null, "parts": null }, { "id": "a", "programs": [ null, " ", "x.exe" ] } ] } }""")]
    [InlineData("""{ "profiles": { "items": [ { "id": "a", "ownVolumes": true, "parts": { "volumes": { "mixer": { "apps": { "x.exe": null } } } } } ] } }""")]
    public void AFileWithMistakesIsReadAndLosesNothing(string json)
    {
        var settings = Fader(JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)!, 40);
        Assert.True(settings.Profiles.Items.Length <= 1);
        foreach (var id in new[] { "a", "gone", null })
        {
            settings = ProfileSwitch.Choose(settings, id);
            Assert.Equal(settings.Profiles.Find(id)?.Id, settings.Profiles.Active);
        }

        Assert.Equal(40, settings.Mixer[MixerChannel.Chat].Percent);
        Assert.Null(settings.Profiles.Chosen);
    }

    [Fact]
    public void WithoutItsProfileEverydayComesBackAllTheSame()
    {
        var settings = Fader(ProfileSwitch.To(Add(Fader(new(), 40), "a", ProfilePart.Volumes, ProfilePart.Board), "a"), 70);
        settings = settings with { Profiles = settings.Profiles with { Items = [] } };
        settings = ProfileSwitch.To(settings, null);
        Assert.Equal((null, 40), (settings.Profiles.Active, settings.Mixer[MixerChannel.Chat].Percent));
        Assert.Equal(new(), settings.Profiles.Usual);
    }

    // Against a second, much simpler way to keep the same values: one dictionary for Everyday and one for each profile.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AnySequenceKeepsEveryValueWhereItBelongs(int seed)
    {
        var random = new Random(seed);
        var settings = new AppSettings();
        var model = new Model();
        var next = 0;
        for (var step = 0; step < 3000; step++)
        {
            var ids = settings.Profiles.Items.Select(profile => profile.Id).ToArray();
            var id = ids.Length == 0 || random.Next(4) == 0 ? null : ids[random.Next(ids.Length)];
            var part = (ProfilePart)random.Next(5);
            switch (random.Next(12))
            {
                case 0 when ids.Length < 4:
                    var added = $"p{next++}";
                    settings = ProfileSwitch.Add(settings, new() { Id = added });
                    model.Own.Add(added, []);
                    model.Kept.Add(added, []);
                    break;
                case 1 when id is not null && random.Next(4) == 0:
                    settings = ProfileSwitch.Remove(settings, id);
                    model.Chosen = model.Chosen == id ? null : model.Chosen;
                    model.TurnOn(model.Active == id ? model.Chosen : model.Active);
                    model.Own.Remove(id);
                    model.Kept.Remove(id);
                    break;
                case 2 or 3 when id is not null:
                    var isOwn = random.Next(3) > 0;
                    settings = ProfileSwitch.SetOwn(settings, id, part, isOwn);
                    model.Keep(id, part, isOwn);
                    break;
                case 4 or 5:
                    settings = ProfileSwitch.To(settings, id);
                    model.TurnOn(id);
                    break;
                case 6:
                    settings = ProfileSwitch.Choose(settings, id);
                    model.TurnOn(id);
                    model.Chosen = id;
                    break;
                default:
                    settings = Edit(settings, model, part, random.Next(5), random.Next(3));
                    break;
            }

            model.Settle();
            settings = JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings), SettingsJsonContext.Default.AppSettings)!;
            Assert.Equal((model.Active, model.Chosen), (settings.Profiles.Active, settings.Profiles.Chosen));
            Assert.Equal(model.Values(), Values(settings));
            Assert.Equal((0.25, 0.5, true), (settings.Audio.Channels.Sounds.Others ?? 0.25, settings.Audio.Channels.Microphone.Level ?? 0.5, settings.Audio.VoiceSource is null));
        }
    }

    private static AppSettings Edit(AppSettings settings, Model model, ProfilePart part, int value, int app)
    {
        switch (part)
        {
            case ProfilePart.Volumes when app == 0:
                model.Set(part, "chat", $"{value}");
                return Fader(settings, value);
            case ProfilePart.Volumes when app == 1:
                model.Set(part, "sounds", $"{value}");
                return settings with { Audio = settings.Audio with { Channels = settings.Audio.Channels with { Sounds = new() { Level = value } } } };
            case ProfilePart.Volumes:
                var key = value % 2 == 0 ? Discord : Spotify;
                model.Set(part, key, value == 4 ? "100" : $"{value}");
                return App(settings, key, app => app.With(new MixLevel(value == 4 ? 100 : value, IsMuted: false)) with { Channel = MixerChannel.Media });
            case ProfilePart.Voice:
                model.Set(part, "preset", $"{value}");
                return settings with { Audio = settings.Audio with { Voice = settings.Audio.Voice with { On = true, Preset = $"{value}" } } };
            case ProfilePart.Changer when app == 0:
                model.Set(part, "changer", value % 2 == 0 ? "True" : "False");
                return Changer(settings, value % 2 == 0);
            case ProfilePart.Changer:
                model.Set(part, "changed voice", $"{value}");
                return settings with { Audio = settings.Audio with { Changer = settings.Audio.Changer with { Voice = $"{value}" } } };
            case ProfilePart.Microphone:
                model.Set(part, "microphone", value == 0 ? "" : $"{value}");
                return Microphone(settings, value == 0 ? null : $"{value}");
            default:
                model.Set(part, "board", value == 0 ? "" : $"{value}");
                return settings with { Window = settings.Window with { LastBoard = value == 0 ? null : $"{value}" } };
        }
    }

    private static string Values(AppSettings settings) => string.Join(
        ' ',
        settings.Mixer[MixerChannel.Chat].Percent,
        settings.Audio.Channels.Sounds.Level ?? 100,
        settings.Mixer.App(Discord).Mix.Percent,
        settings.Mixer.App(Spotify).Mix.Percent,
        settings.Audio.Voice.Preset,
        settings.Audio.Changer.IsOn,
        settings.Audio.Changer.Voice,
        settings.Audio.Microphone?.DeviceId,
        settings.Window.LastBoard);

    private static AppSettings Add(AppSettings settings, string id, params ProfilePart[] parts) =>
        parts.Aggregate(ProfileSwitch.Add(settings, new() { Id = id }), (settings, part) => ProfileSwitch.SetOwn(settings, id, part, isOwn: true));

    private static AppSettings Fader(AppSettings settings, int percent) =>
        settings with { Mixer = settings.Mixer.With(MixerChannel.Chat, new MixLevel(percent, IsMuted: false)) };

    private static AppSettings App(AppSettings settings, string key, Func<MixerAppSettings, MixerAppSettings> change) =>
        settings with { Mixer = settings.Mixer.With(key, change) };

    private static AppSettings Microphone(AppSettings settings, string? id) =>
        settings with { Audio = settings.Audio with { Microphone = id is null ? null : new() { DeviceId = id } } };

    private static AppSettings Changer(AppSettings settings, bool isOn) =>
        settings with { Audio = settings.Audio with { Changer = settings.Audio.Changer with { On = isOn } } };

    private static AppSettings Unmuted(AppSettings settings) => settings with
    {
        Audio = settings.Audio with { Channels = settings.Audio.Channels with { Microphone = new() { Muted = false } } },
    };

    private sealed class Model
    {
        private static readonly (ProfilePart Part, string Name, string Default)[] All =
        [
            (ProfilePart.Volumes, "chat", "100"), (ProfilePart.Volumes, "sounds", "100"), (ProfilePart.Volumes, Discord, "100"), (ProfilePart.Volumes, Spotify, "100"),
            (ProfilePart.Voice, "preset", ""), (ProfilePart.Changer, "changer", "False"), (ProfilePart.Changer, "changed voice", ""),
            (ProfilePart.Microphone, "microphone", ""), (ProfilePart.Board, "board", ""),
        ];

        private readonly Dictionary<string, string> _everyday = [];

        // The apps whose level was once another one than in Everyday when a profile went off.
        private readonly HashSet<(string Id, string App)> _different = [];

        public string? Active { get; private set; }

        public string? Chosen { get; set; }

        public Dictionary<string, Dictionary<string, string>> Own { get; } = [];

        public Dictionary<string, HashSet<ProfilePart>> Kept { get; } = [];

        public void TurnOn(string? id)
        {
            if (id != Active)
            {
                ForgetSame();
                Active = id;
            }
        }

        public void Keep(string id, ProfilePart part, bool isOwn)
        {
            if (id == Active && Kept[id].Contains(part) != isOwn)
            {
                ForgetSame();
            }

            if (isOwn)
            {
                Kept[id].Add(part);
            }
            else
            {
                Kept[id].Remove(part);
            }
        }

        public void Set(ProfilePart part, string name, string value) => (IsOwn(part) ? Own[Active!] : _everyday)[name] = value;

        // A profile that is on has taken over what Everyday has, except for the apps.
        public void Settle()
        {
            foreach (var (part, name, _) in All.Where(value => IsOwn(value.Part) && !value.Name.EndsWith(".exe", StringComparison.Ordinal)))
            {
                Own[Active!].TryAdd(name, Everyday(name));
            }
        }

        public string Values() => string.Join(' ', All.Select(value => IsOwn(value.Part) && Own[Active!].TryGetValue(value.Name, out var own) ? own : Everyday(value.Name)));

        // Going on to follow Everyday is what an app does that is as loud there.
        private void ForgetSame()
        {
            foreach (var app in IsOwn(ProfilePart.Volumes) ? new[] { Discord, Spotify } : [])
            {
                if (Own[Active!].TryGetValue(app, out var own) && own == Everyday(app) && !_different.Contains((Active!, app)))
                {
                    Own[Active!].Remove(app);
                }
                else if (Own[Active!].ContainsKey(app))
                {
                    _different.Add((Active!, app));
                }
            }
        }

        private bool IsOwn(ProfilePart part) => Active is not null && Kept[Active].Contains(part);

        private string Everyday(string name) => _everyday.GetValueOrDefault(name) ?? All.First(value => value.Name == name).Default;
    }
}
