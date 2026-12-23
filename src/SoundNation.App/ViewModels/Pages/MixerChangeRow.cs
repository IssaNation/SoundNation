using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One line of the dialog that says what SoundNation changed.
/// </summary>
/// <param name="names">Knows what the user calls the devices.</param>
/// <param name="change">The change.</param>
internal sealed class MixerChangeRow(DeviceNames names, MixerChange change)
{
    public string App { get; } = change.AppName;

    public string Device { get; } = names.Of(change.DeviceId, change.DeviceName);

    public string Before { get; } = Describe(change.Before);

    public string Now { get; } = change.Now is { } now ? Describe(now) : Texts.Mixer_ChangesEnded;

    /// <summary>Gets the whole line for a screen reader.</summary>
    public string Text => Texts.Mixer_ChangesRow.With(App, Device, Before, Now);

    private static string Describe(MixLevel level) => level.IsMuted ? Texts.Level_Muted : Texts.Level_Percent.With(level.Percent);
}
