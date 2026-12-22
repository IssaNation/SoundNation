using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Core.Library;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// A sound on the Hotkeys page with its hotkey.
/// </summary>
internal sealed partial class HotkeyRow : ViewModelBase
{
    public HotkeyRow(AppServices services, Sound sound)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(sound);

        Pictures = services.Pictures;
        Sound = sound;
        Hotkey = new(services, sound.Id);
    }

    public SoundPictures Pictures { get; }

    /// <summary>Gets or sets the sound as it is now.</summary>
    [ObservableProperty]
    public partial Sound Sound { get; set; }

    public HotkeyBoxViewModel Hotkey { get; }
}
