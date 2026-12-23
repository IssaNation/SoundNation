using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One line of the dialog that says what SoundNation changed: a program that plays on another device.
/// </summary>
/// <param name="services">Knows the devices and their names.</param>
/// <param name="change">The change.</param>
internal sealed class MixerDeviceRow(AppServices services, MixerDeviceChange change)
{
    /// <summary>Gets the program's file.</summary>
    public string Program { get; } = change.Program;

    public string App { get; } = change.AppName;

    public string Text { get; } = Describe(services, change);

    /// <summary>Gets what the button to keep the device says to a screen reader.</summary>
    public string KeepName => Texts.MixerDevice_KeepNamed.With(App);

    private static string Describe(AppServices services, MixerDeviceChange change)
    {
        var before = NameOf(services, change.Before);
        if (!change.IsToPutBack)
        {
            return Texts.MixerDevice_ChangesRow.With(NameOf(services, change.Now), before);
        }

        var isAbsent = change.Before.Kind == MixerDeviceKind.Chosen
            && !services.Devices.Playback.Any(device => string.Equals(device.Id, change.Before.Id, StringComparison.OrdinalIgnoreCase));
        return (isAbsent ? Texts.MixerDevice_ChangesAbsent : Texts.MixerDevice_ChangesLater).With(before);
    }

    private static string NameOf(AppServices services, MixerDevice device) => device.Kind switch
    {
        MixerDeviceKind.Default => Texts.MixerDevice_DefaultUnknown,
        MixerDeviceKind.Chosen => services.DeviceNames.Of(device.Id, device.Name) ?? Texts.Device_Unknown,
        _ => Texts.MixerDevice_Several,
    };
}
