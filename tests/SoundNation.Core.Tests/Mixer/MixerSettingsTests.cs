using System.Text.Json;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Mixer;

public sealed class MixerSettingsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task EverythingRoundTripsWithUnknownKeys()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """
            {
              "mixer": {
                "game": { "percent": 40, "x": 1 },
                "chat": null,
                "media": { "percent": 140 },
                "balance": -30,
                "apps": {
                  "a.exe": { "channel": "Media", "percent": 0, "muted": true, "y": 2 },
                  "b.exe": { "channel": "FromTheFuture", "leftAlone": true },
                  "c.exe": null
                },
                "z": 3
              }
            }
            """,
            TestContext.Current.CancellationToken);
        using var store = new JsonSettingsStore(path);
        await store.SaveAsync(await store.LoadAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        var mixer = (await store.LoadAsync(TestContext.Current.CancellationToken)).Mixer;

        Assert.Equal(new(40, IsMuted: false), mixer[MixerChannel.Game]);
        Assert.Equal(MixLevel.Neutral, mixer[MixerChannel.Chat]);
        Assert.Equal(MixLevel.Neutral, mixer[MixerChannel.Media]);
        Assert.Equal(-30, mixer.EffectiveBalance);
        Assert.Equal((MixerChannel.Media, new MixLevel(0, IsMuted: true)), (mixer.App("a.exe").Channel, mixer.App("a.exe").Mix));
        Assert.Equal((null, true), (mixer.App("b.exe").Channel, mixer.App("b.exe").IsLeftAlone));
        Assert.Equal(MixLevel.Neutral, mixer.App("c.exe").Mix);
        Assert.Equal((1, 2, 3), (Number(mixer.Game.UnknownKeys, "x"), Number(mixer.App("a.exe").UnknownKeys, "y"), Number(mixer.UnknownKeys, "z")));

        static int Number(IDictionary<string, JsonElement>? keys, string key) => keys![key].GetInt32();
    }

    [Fact]
    public void AnAppWithNothingChosenIsForgotten()
    {
        var mixer = new MixerSettings().With("a.exe", app => app.With(new MixLevel(40, IsMuted: true)));
        Assert.Single(mixer.Apps);
        Assert.Empty(mixer.With("a.exe", app => app.With(MixLevel.Neutral)).Apps);
    }

    [Fact]
    public void NeutralChangesNoAppButKeepsWhereTheyAre()
    {
        var mixer = new MixerSettings { Balance = 50 }
            .With(MixerChannel.Other, new(10, IsMuted: true))
            .With("a.exe", app => app.With(new MixLevel(40, IsMuted: true)) with { Channel = MixerChannel.Chat })
            .With("b.exe", app => app with { LeftAlone = true })
            .Neutral();
        var wish = new MixerWish { Settings = mixer };

        Assert.All(["a.exe", "b.exe", "c.exe"], key => Assert.Equal((1, false), wish.For(key, null)));
        Assert.Equal(MixerChannel.Chat, wish.ChannelOf("a.exe", null));
        Assert.True(mixer.App("b.exe").IsLeftAlone);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(-100, 1, 0)]
    [InlineData(100, 0, 1)]
    [InlineData(25, 0.75f, 1)]
    [InlineData(-25, 1, 0.75f)]
    [InlineData(-400, 1, 0)]
    public void TheBalanceTakesFromOneSideOnly(int balance, float game, float chat)
    {
        var wish = new MixerWish { Settings = new() { Balance = balance }, SeenGames = ["game.exe"] };
        Assert.Equal((game, false), wish.For("game.exe", null));
        Assert.Equal((chat, false), wish.For("discord.exe", null));
        Assert.Equal((1, false), wish.For("chrome.exe", null));
        Assert.Equal((1, false), wish.For("a.exe", null));
    }

    [Fact]
    public void LevelsMultiplyAndMutesAdd()
    {
        var wish = new MixerWish
        {
            Settings = new MixerSettings { Balance = 50 }
                .With(MixerChannel.Game, new(50, IsMuted: false))
                .With("a.exe", app => app.With(new MixLevel(50, IsMuted: false)) with { Channel = MixerChannel.Game })
                .With("b.exe", app => app.With(new MixLevel(50, IsMuted: true)))
                .With("c.exe", app => app.With(new MixLevel(50, IsMuted: true)) with { LeftAlone = true }),
        };

        Assert.Equal((0.125f, false), wish.For("a.exe", null));
        Assert.Equal((0.5f, true), wish.For("b.exe", null));
        Assert.Equal((0.5f, true), (wish with { IsAllMuted = true }).For("b.exe", null));
        Assert.Equal((1, true), (wish with { IsAllMuted = true }).For("d.exe", null));
        Assert.Equal((1, false), (wish with { IsAllMuted = true }).For("c.exe", null));
    }
}
