using SoundNation.App.ViewModels;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;

namespace SoundNation.App.Shell;

/// <summary>
/// One channel of the mixer in the small window at the tray icon.
/// </summary>
internal sealed class FlyoutChannel(IMixer mixer, MixerChannel channel) : ViewModelBase
{
    public string Name => IndicatorContent.NameOf(channel);

    public string MuteName => Texts.Flyout_MuteChannel.With(Name);

    /// <summary>Gets or sets the level, from 0 to 1.</summary>
    public double Level
    {
        get => Mix.Percent / 100.0;
        set
        {
            if ((int)Math.Round(value * 100) is var percent && percent != Mix.Percent)
            {
                mixer.SetChannel(channel, Mix with { Percent = percent });
            }
        }
    }

    public bool IsMuted
    {
        get => Mix.IsMuted;
        set
        {
            if (value != IsMuted)
            {
                mixer.SetChannel(channel, Mix with { IsMuted = value });
            }
        }
    }

    /// <summary>Gets a value indicating whether it is silent, because of its own mute or that of everything.</summary>
    public bool IsSilent => IsMuted || mixer.State.IsAllMuted;

    private MixLevel Mix => mixer.State[channel];

    /// <summary>
    /// Shows how it is now.
    /// </summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}
