using Avalonia.Headless.XUnit;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Settings;
using SoundNation.Core.Tests.Mixer;

namespace SoundNation.App.Tests;

/// <summary>
/// Profiles together with what else changes the settings. What a switch does with the settings is in <c>ProfileSwitchTests</c>.
/// </summary>
public sealed class ProfileControlTests
{
    [AvaloniaFact]
    public async Task ASliderThatWasJustMovedCountsForTheProfileThatWasOn()
    {
        using var app = new TestApp();
        await app.StartAsync();
        using var mixer = new MixerControl(app.Settings, app.Services.Audio, new FakeScreen(), app.Services.Paths, new FakeWindows(TimeProvider.System).Connect, app.Services.Log.Write);
        app.Services.Mixer = mixer;
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game", "game.exe");
        Assert.Null(profiles.Active);

        mixer.SetChannel(MixerChannel.Chat, new(40, IsMuted: false));
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.5);
        profiles.Choose(id);
        Assert.True(profiles.IsOwn(ProfilePart.Volumes));
        Assert.Equal((40, 0.5f), (mixer.State[MixerChannel.Chat].Percent, app.Engine.Channels[EngineChannel.Sounds].Me));

        mixer.SetChannel(MixerChannel.Chat, new(70, IsMuted: false));
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.25);
        profiles.Choose(null);
        Assert.Equal((40, 0.5f), (mixer.State[MixerChannel.Chat].Percent, app.Engine.Channels[EngineChannel.Sounds].Me));

        profiles.Choose(id);
        Assert.Equal((70, 0.25f), (mixer.State[MixerChannel.Chat].Percent, app.Engine.Channels[EngineChannel.Sounds].Me));
        await TestApp.WaitUntilAsync(() => app.Store.Stored.Profiles.Active == id && app.Store.Stored.Mixer[MixerChannel.Chat].Percent == 70);
        mixer.Dispose();
        Assert.True(mixer.Stop(TimeSpan.FromSeconds(20)));
    }

    [AvaloniaFact]
    public async Task AnotherMicrophoneEndsOnlyForMeMutedInTheSameSave()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.SetOwn(id, ProfilePart.Microphone, isOwn: true);
        profiles.Choose(id);
        app.Services.Audio.SelectDevice(EndpointRole.Microphone, new("{other}", "Other", AudioDeviceDirection.Capture, 48000, 1));
        profiles.Choose(null);
        app.Services.Audio.SetMuted(EngineChannel.Microphone, false);
        app.Services.Audio.SetOnlyForMe(true);
        Assert.True(app.Services.Audio.IsOnlyForMe);
        app.Engine.WatchMicrophone();
        var saves = app.Store.Saved.Count;

        profiles.Choose(id);

        Assert.False(app.Engine.WasMicrophoneHeard);
        Assert.False(app.Services.Audio.IsOnlyForMe);
        Assert.Equal("{other}", app.Settings.Current.Audio.Microphone?.DeviceId);
        Assert.Equal(Texts.OnlyForMe_Ended, app.Services.Notices.Text);
        await TestApp.WaitUntilAsync(() => app.Store.Saved.Count > saves);
        Assert.True(app.Store.Saved[saves].Audio.MicrophoneMix.Muted);
        Assert.Equal("{other}", app.Store.Saved[saves].Audio.Microphone?.DeviceId);
    }

    [AvaloniaFact]
    public async Task EveryChangeIsToldOnce()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var profiles = app.Services.Profiles;
        var changes = 0;
        profiles.Changed += (_, _) => changes++;

        var id = profiles.Create(" Game ", "Game.exe");
        Assert.Equal(1, changes);
        Assert.Equal(("Game", "game.exe"), (profiles.All[0].Name, profiles.All[0].Programs[0]));

        app.Services.Audio.SetMuted(EngineChannel.Microphone, !app.Services.Audio.Microphone.Muted);
        profiles.Choose(null);
        Assert.Equal(1, changes);

        profiles.Rename(id, "Other");
        profiles.SetPlayOn(id, new AudioDeviceChoice { DeviceId = "{headset}" });
        profiles.Choose(id);
        profiles.Delete(id);
        Assert.Equal(5, changes);
        Assert.Empty(profiles.All);
        Assert.Null(profiles.Active);
    }

    [AvaloniaFact]
    public void ANewNameIsFreeAndNotTooLong()
    {
        using var app = new TestApp();
        var profiles = app.Services.Profiles;
        Assert.Equal("Game", profiles.FindFreeName(" Game "));
        var id = profiles.Create("Game");
        Assert.True(profiles.IsTaken("GAME"));
        Assert.False(profiles.IsTaken("GAME", except: id));
        Assert.Equal("game (2)", profiles.FindFreeName("game"));
        Assert.Equal("Everyday (2)", profiles.FindFreeName("Everyday"));

        profiles.Create(profiles.FindFreeName("game"));
        Assert.Equal("Game (3)", profiles.FindFreeName("Game"));
        var name = new string('a', 60);
        Assert.Equal(name[..40], profiles.FindFreeName(name));
        profiles.Create(profiles.FindFreeName(name));
        Assert.Equal(name[..36] + " (2)", profiles.FindFreeName(name));
    }

    [AvaloniaFact]
    public void AProfileIsOnForAGameUntilTheUserChoosesIt()
    {
        using var app = new TestApp();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game", "game.exe");
        Assert.False(profiles.IsOnForGame);

        app.StartGame(id);
        Assert.True(profiles.IsOnForGame);
        Assert.Null(profiles.Chosen);

        profiles.Choose(id);
        Assert.False(profiles.IsOnForGame);
        Assert.Equal(id, profiles.Chosen?.Id);
    }
}
