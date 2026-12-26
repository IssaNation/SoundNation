using System.Text.Json.Nodes;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class SoundAndAudioSettingsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("""{ "schemaVersion": 1 }""")]
    [InlineData("""{ "sounds": null, "audio": null }""")]
    [InlineData("""{ "sounds": {}, "audio": {} }""")]
    [InlineData("""{ "audio": { "channels": null } }""")]
    [InlineData("""{ "audio": { "channels": { "microphone": null, "sounds": {} } } }""")]
    public async Task WhatIsMissingMeansTheDefault(string json)
    {
        var settings = await LoadAsync(json);

        Assert.Equal(new AppSettings(), settings);
        Assert.True(settings.Sounds.EffectiveNormalize);
        Assert.Equal(-18, settings.Sounds.EffectiveTargetLufs);
        Assert.Equal(1L << 30, settings.Sounds.EffectiveMemoryBudgetBytes);
        Assert.Null(settings.Audio.Me);
        Assert.Null(settings.Audio.Others);
        Assert.Null(settings.Audio.Microphone);
        Assert.Equal(VoiceSourceChoice.None, settings.Audio.EffectiveVoiceSource);
        Assert.Equal(TimeSpan.FromMilliseconds(40), settings.Audio.EffectiveBufferDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(50), settings.Audio.EffectiveMicrophoneQueueDuration);
        Assert.Equal(new ChannelMix(1, Muted: true, 0, 1), settings.Audio.MicrophoneMix);
        Assert.Equal(new ChannelMix(1, Muted: false, 1, 1), settings.Audio.SoundsMix);
    }

    [Fact]
    public async Task ZeroAndOffSurviveARoundTrip()
    {
        // Every value here differs from its default and is what a missing key must not turn into.
        var silent = new ChannelSettings { Level = 0, Muted = false, Me = 0, Others = 0 };
        var saved = new AppSettings
        {
            Sounds = new() { Normalize = false },
            Audio = new() { VoiceSource = VoiceSourceChoice.None, Channels = new() { Microphone = silent, Sounds = silent } },
        };
        var path = _directory.Combine("settings.json");
        using var store = new JsonSettingsStore(path);

        await store.SaveAsync(saved, _cancellationToken);
        var loaded = await store.LoadAsync(_cancellationToken);

        Assert.Equal(saved, loaded);
        Assert.False(loaded.Sounds.EffectiveNormalize);
        Assert.Equal(VoiceSourceChoice.None, loaded.Audio.EffectiveVoiceSource);
        Assert.Equal(new ChannelMix(0, Muted: false, 0, 0), loaded.Audio.MicrophoneMix);
        Assert.Equal(new ChannelMix(0, Muted: false, 0, 0), loaded.Audio.SoundsMix);
    }

    [Fact]
    public async Task EveryValueAndEveryUnknownKeyRoundTrips()
    {
        const string Json = """
            {
              "schemaVersion": 1,
              "sounds": { "normalize": false, "targetLufs": -16.5, "memoryBudgetMb": 512, "oneAtATime": true, "x": 1 },
              "hotkeys": {
                "paused": true, "stopAll": { "keys": "F5", "reserved": true, "x": 9 }, "muteMicrophone": { "keys": "Mouse4", "reserved": false },
                "hearYourself": { "keys": "F6", "reserved": false }, "pause": { "keys": "F7", "reserved": false }, "muteTones": false, "x": 10
              },
              "audio": {
                "me": { "deviceId": "{me}", "name": "Headphones", "x": 2 },
                "meFollowsOutput": true,
                "others": { "deviceId": "{others}", "name": "Cable", "x": 3 },
                "microphone": { "deviceId": "{mic}", "name": "Mic", "x": 4 },
                "voiceSource": "External",
                "allowedFeedbackPair": { "othersDeviceId": "{others}", "microphoneDeviceId": "{mic}", "x": 5 },
                "bufferMilliseconds": 60,
                "microphoneQueueMilliseconds": 80,
                "channels": {
                  "microphone": { "level": 0.5, "muted": false, "me": 0.25, "others": 2, "x": 6 },
                  "sounds": { "level": 1.5, "muted": true, "me": 0, "others": 1, "x": 7 },
                  "x": 8
                },
                "voice": {
                  "on": true,
                  "preset": "a",
                  "effects": {
                    "gain": -3, "lowCut": false, "noiseSuppression": false, "noiseSuppressionStrength": 0.5, "gate": true, "gateThreshold": -40, "equalizer": false,
                    "bass": 1, "warmth": 2, "mids": 3, "clarity": 4, "brightness": 5, "compressor": false, "compressorAmount": 0.75, "x": 11
                  },
                  "presets": [
                    {
                      "id": "a",
                      "name": "Mine",
                      "effects": {
                        "gain": -3, "lowCut": false, "noiseSuppression": false, "noiseSuppressionStrength": 0.5, "gate": true, "gateThreshold": -40, "equalizer": false,
                        "bass": 1, "warmth": 2, "mids": 3, "clarity": 4, "brightness": 5, "compressor": false, "compressorAmount": 0.75, "x": 12
                      },
                      "x": 13
                    }
                  ],
                  "x": 14
                },
                "changer": {
                  "on": true, "voice": "anna", "engine": "E:\\Engine", "engineHome": "E:\\Home", "shortDelay": true, "keepReady": false,
                  "tunings": { "anna": { "pitch": 7, "formant": -1.5, "indexRate": 0.25, "volumeRate": 0, "x": 15 } },
                  "x": 16
                },
                "x": 9
              }
            }
            """;

        var settings = await LoadAsync(Json);
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));
        await store.SaveAsync(settings with { CloseToTray = true }, _cancellationToken);

        var saved = JsonNode.Parse(await File.ReadAllTextAsync(store.FilePath, _cancellationToken))!;
        var expected = JsonNode.Parse(Json)!;
        Assert.True(JsonNode.DeepEquals(expected["sounds"], saved["sounds"]), saved["sounds"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(expected["audio"], saved["audio"]), saved["audio"]!.ToJsonString());
        Assert.Equal(TimeSpan.FromMilliseconds(60), settings.Audio.EffectiveBufferDuration);
        Assert.Equal(new ChannelMix(0.5f, Muted: false, 0.25f, 2), settings.Audio.MicrophoneMix);
        Assert.Equal((-3, 0.5, -40, 5, 0.75), settings.Audio.Voice.ActiveEffects switch
        {
            var voice => (voice.Gain, voice.NoiseSuppressionStrength, voice.GateThreshold, voice.Brightness, voice.CompressorAmount),
        });
    }

    [Fact]
    public async Task ValuesOutOfRangeAreNotUsed()
    {
        var settings = await LoadAsync(
            """
            {
              "sounds": { "targetLufs": 3, "memoryBudgetMb": -5 },
              "audio": {
                "bufferMilliseconds": 0, "microphoneQueueMilliseconds": 5000, "voiceSource": "Robot",
                "channels": { "sounds": { "level": -1, "me": 100 } }
              }
            }
            """);

        Assert.Equal(PlaybackGain.MaxTargetLufs, settings.Sounds.EffectiveTargetLufs);
        Assert.Equal(128L << 20, settings.Sounds.EffectiveMemoryBudgetBytes);
        Assert.Equal(TimeSpan.FromMilliseconds(40), settings.Audio.EffectiveBufferDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(50), settings.Audio.EffectiveMicrophoneQueueDuration);
        Assert.Equal(VoiceSourceChoice.None, settings.Audio.EffectiveVoiceSource);
        Assert.Equal(new ChannelMix(1, Muted: false, 1, 1), settings.Audio.SoundsMix);
    }

    [Fact]
    public async Task ANumberJsonCannotHoldDoesNotStopLaterSaves()
    {
        var settings = await LoadAsync(
            """{ "sounds": { "targetLufs": -1e999 }, "audio": { "channels": { "sounds": { "level": 1e999 } } } }""");
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));

        await store.SaveAsync(settings, _cancellationToken);

        Assert.Null(settings.Sounds.TargetLufs);
        Assert.Null(settings.Audio.Channels.Sounds.Level);
    }

    [Fact]
    public void AFeedbackApprovalCountsOnlyForItsPair()
    {
        var audio = new AudioSettings { AllowedFeedbackPair = new() { OthersDeviceId = "{a}", MicrophoneDeviceId = "{b}" } };

        Assert.True(audio.IsFeedbackPairAllowed("{A}", "{b}"));
        Assert.False(audio.IsFeedbackPairAllowed("{a}", "{c}"));
        Assert.False(audio.IsFeedbackPairAllowed("{c}", "{b}"));
        Assert.False(new AudioSettings().IsFeedbackPairAllowed("{a}", "{b}"));
    }

    private async Task<AppSettings> LoadAsync(string json)
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(path, json, _cancellationToken);
        using var store = new JsonSettingsStore(path);
        var loaded = await store.LoadAsync(_cancellationToken);
        Assert.Null(store.UnreadableCopyPath);
        return loaded;
    }
}
