using SoundNation.App.Services;
using SoundNation.Core.Settings;

namespace SoundNation.App.Shell;

/// <summary>
/// Shows the <see cref="IndicatorWindow"/> when a hotkey has changed something, unless the user turned that off. It
/// follows the hotkeys for as long as they are there.
/// </summary>
internal sealed class Indicator
{
    private readonly AppServices _services;

    public Indicator(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        services.Hotkeys.Adjusted += OnAdjusted;
    }

    /// <summary>Gets the window, or <see langword="null"/> before it is first needed.</summary>
    internal IndicatorWindow? Window { get; private set; }

    private void OnAdjusted(object? sender, HotkeyAction action)
    {
        if (_services.Settings.Current.Hotkeys.EffectiveShowChanges && IndicatorContent.For(action, _services) is { } content)
        {
            Window ??= new();
            Window.Show(content);
        }
    }
}
