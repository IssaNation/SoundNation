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

    private static HotkeySetting KeyFor(HotkeyAction action) => HotkeySetting.For(Chord.Parse($"F{(int)action + 1}"))!;
}
