using SoundNation.Core.Hotkeys;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class HotkeySettingsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task TheHotkeyOfEveryActionIsKeptApartAndSaved()
    {
        var actions = Enum.GetValues<HotkeyAction>();
        var hotkeys = actions.Aggregate(new HotkeySettings { ShowChanges = false }, (settings, action) => settings.With(action, KeyFor(action)));
        using var store = new JsonSettingsStore(_directory.Combine("settings.json"));
        await store.SaveAsync(new AppSettings { Hotkeys = hotkeys }, TestContext.Current.CancellationToken);

        var loaded = (await store.LoadAsync(TestContext.Current.CancellationToken)).Hotkeys;

        Assert.All(actions, action => Assert.Equal(KeyFor(action).Keys, loaded.Get(action)?.Keys));
        Assert.False(loaded.EffectiveShowChanges);
    }

    [Fact]
    public void ChangesAreShownUnlessTheUserTurnedThatOff() => Assert.True(new HotkeySettings().EffectiveShowChanges);

    // As a version without the voice changer wrote it, or one that has something this one does not know.
    [Fact]
    public async Task HotkeysOfAnotherVersionAreKept()
    {
        var path = _directory.Combine("settings.json");
        await File.WriteAllTextAsync(
            path,
            """{ "schemaVersion": 1, "hotkeys": { "switchOutput": { "keys": "F8" }, "somethingNew": { "keys": "F9" } } }""",
            TestContext.Current.CancellationToken);
        using var store = new JsonSettingsStore(path);

        var loaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal((null, "F8"), (loaded.Hotkeys.Get(HotkeyAction.VoiceChanger), loaded.Hotkeys.Get(HotkeyAction.SwitchOutput)?.Keys));
        await store.SaveAsync(loaded with { Hotkeys = loaded.Hotkeys.With(HotkeyAction.VoiceChanger, KeyFor(HotkeyAction.StopAll)) }, TestContext.Current.CancellationToken);

        var saved = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Contains("\"somethingNew\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"voiceChanger\"", saved, StringComparison.Ordinal);
    }

    private static HotkeySetting KeyFor(HotkeyAction action) => HotkeySetting.For(Chord.Parse($"F{(int)action + 1}"))!;
}
