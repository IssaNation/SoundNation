using System.Text.Json;
using SoundNation.Core.Settings;
using SoundNation.Core.Voice;

namespace SoundNation.Core.Tests.Voice;

public sealed class VoiceSettingsTests
{
    [Fact]
    public void NothingChosenMeansOffWithTheClearPresetReady()
    {
        var voice = new VoiceSettings();

        Assert.False(voice.IsOn);
        Assert.True(voice.ActiveEffects.IsNeutral);
        Assert.Equal(VoicePresets.Clear, voice.ChosenPreset);
        Assert.Equal(VoicePresets.Clear.Effects, voice.ChosenEffects);
        Assert.Equal(VoicePresets.Clear.Effects, (voice with { On = true }).ActiveEffects);
    }

    [Fact]
    public void EveryPresetSurvivesBeingStored()
    {
        foreach (var preset in VoicePresets.All)
        {
            var stored = new VoiceSettings { Preset = preset.Id, Effects = new VoiceEffectSettings().With(preset.Effects) };

            Assert.Equal(preset, stored.ChosenPreset);
            Assert.Equal(preset.Effects, stored.ChosenEffects);
            Assert.False(preset.Effects.IsNeutral);
        }
    }

    [Fact]
    public async Task WhatIsChosenAndWhatALaterBuildAddsSurviveTheFile()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """{ "audio": { "voice": { "on": true, "preset": "a", "effects": { "gain": 4.5, "reverb": 1 }, "presets": [{ "id": "a", "name": "Mine", "effects": { "gate": true } }], "later": 2 } } }""",
            TestContext.Current.CancellationToken);
        using var store = new JsonSettingsStore(path);
        var loaded = await store.LoadAsync(TestContext.Current.CancellationToken);

        var voice = loaded.Audio.Voice;
        Assert.Equal(VoicePresets.Clear.Effects with { Gain = 4.5 }, voice.ActiveEffects);
        Assert.Equal(new("a", "Mine", VoicePresets.Clear.Effects with { Gate = true }, IsOwn: true), voice.ChosenPreset);

        await store.SaveAsync(loaded with { Audio = loaded.Audio with { Voice = voice with { Effects = voice.Effects.With(VoicePresets.Clear.Effects) } } }, TestContext.Current.CancellationToken);
        var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Contains("\"reverb\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"later\": 2", json, StringComparison.Ordinal);
        Assert.Contains("\"gain\": 0,", json, StringComparison.Ordinal);
        Assert.DoesNotContain("isOn", json, StringComparison.Ordinal);
        Assert.DoesNotContain("chosenEffects", json, StringComparison.Ordinal);
        Assert.DoesNotContain("chosenPreset", json, StringComparison.Ordinal);
        Assert.DoesNotContain("allPresets", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueOutOfRangeIsTheDefault()
    {
        var effects = new VoiceEffectSettings { Gain = 31, GateThreshold = 0, NoiseSuppressionStrength = -0.1, CompressorAmount = 1.1, Bass = 13, Mids = double.NaN };

        Assert.Equal(VoicePresets.Clear.Effects, new VoiceSettings { Effects = effects }.ChosenEffects);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[null]")]
    public void AnEmptyListOfPresetsLosesNothingElse(string presets)
    {
        var json = $$"""{ "setup": { "completed": true }, "audio": { "voice": { "on": true, "presets": {{presets}} } } }""";

        var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)!;

        Assert.True(settings.Setup.Completed && settings.Audio.Voice.IsOn);
        Assert.Empty(settings.Audio.Voice.Presets);
        Assert.Contains("\"presets\": []", JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings), StringComparison.Ordinal);
    }

    // The app allows no such names. But a name that was free can be that of a preset of SoundNation in another language.
    [Fact]
    public void EachPresetHasANameOfItsOwn()
    {
        string[] names = ["Same", " same ", "Same (2)", $"  {VoicePresets.Clear.Name.ToUpperInvariant()}"];
        var voice = new VoiceSettings { Presets = [.. names.Select((name, i) => new VoicePresetSettings { Id = $"{i}", Name = name })] };

        Assert.Equal(
            ["Same", "same (2)", "Same (2) (2)", $"{VoicePresets.Clear.Name.ToUpperInvariant()} (2)"],
            voice.AllPresets.Where(preset => preset.IsOwn).Select(preset => preset.Name));
    }

    [Fact]
    public void OwnPresetsComeAfterTheOthersAndMistakesAreLeftOut()
    {
        static VoicePresetSettings Own(string? id, string? name) => new() { Id = id, Name = name, Effects = new() { Gain = 3 } };
        var voice = new VoiceSettings
        {
            Preset = "a",
            Presets = [Own("a", " Mine "), Own("a", "Twice"), Own(null, "No ID"), Own("b", " "), Own(VoicePresets.ClearId, "Not mine"), Own(VoicePresets.NoneId, "None"), null!],
        };

        var own = Assert.Single(voice.AllPresets, preset => preset.IsOwn);
        Assert.Equal(("a", "Mine", 3), (own.Id, own.Name, own.Effects.Gain));
        Assert.Equal(own, voice.AllPresets[^1]);
        Assert.Equal(own, voice.ChosenPreset);
        Assert.Null((voice with { Preset = VoicePresets.NoneId }).ChosenPreset);
        Assert.Null((voice with { Preset = "deleted" }).ChosenPreset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToneAndEvennessWithoutAnAmountDoNothing(bool on)
    {
        Assert.True(new VoiceEffects { Equalizer = on, Compressor = on, GateThreshold = -50, NoiseSuppressionStrength = 1 }.IsNeutral);
        Assert.Equal(!on, new VoiceEffects { Equalizer = on, Bass = 1 }.IsNeutral);
        Assert.Equal(!on, new VoiceEffects { Compressor = on, CompressorAmount = 0.1 }.IsNeutral);
    }
}
