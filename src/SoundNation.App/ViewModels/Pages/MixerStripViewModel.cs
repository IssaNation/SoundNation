using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.Core.Mixer;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One strip of the mixer: a fader with a mute and a meter. It is a channel with its apps, or the microphone or the
/// sounds.
/// </summary>
/// <param name="name">Its name.</param>
/// <param name="muteName">The name of its mute button for a screen reader.</param>
/// <param name="read">Gets its level and mute. A level of 1 is 100 %.</param>
/// <param name="setLevel">Sets the level.</param>
/// <param name="setMuted">Sets the mute.</param>
internal sealed partial class MixerStripViewModel(
    string name,
    string muteName,
    Func<(double Level, bool IsMuted)> read,
    Action<double> setLevel,
    Action<bool> setMuted) : ViewModelBase
{
    public string Name { get; } = name;

    public string MuteName { get; } = muteName;

    /// <summary>Gets the channel, or <see langword="null"/> for what SoundNation plays itself.</summary>
    public MixerChannel? Channel { get; init; }

    public bool IsChannel => Channel is not null;

    public bool IsGame => Channel == MixerChannel.Game;

    public bool IsChat => Channel == MixerChannel.Chat;

    public bool IsMedia => Channel == MixerChannel.Media;

    public bool IsOther => Channel == MixerChannel.Other;

    public bool IsMicrophone { get; init; }

    public bool IsSounds => !IsChannel && !IsMicrophone;

    /// <summary>Gets the level with the fader at the top.</summary>
    public double Maximum { get; init; } = 1;

    /// <summary>Gets a value indicating whether there is anything to show in a meter.</summary>
    public bool HasMeter { get; init; } = true;

    /// <summary>Gets the words on the button that opens the page about it.</summary>
    public string? LinkText { get; init; }

    public ICommand? LinkCommand { get; init; }

    /// <summary>Gets the apps in the channel.</summary>
    public ObservableCollection<MixerAppViewModel> Apps { get; } = [];

    /// <summary>Gets what belongs in the channel, for while there is nothing in it.</summary>
    public string? EmptyText { get; init; }

    /// <summary>Gets or sets the level. 1 is 100 %.</summary>
    public double Level
    {
        get => read().Level;
        set
        {
            if (value != Level)
            {
                setLevel(value);
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether the user muted it.</summary>
    public bool IsMuted
    {
        get => read().IsMuted;
        set
        {
            if (value != IsMuted)
            {
                setMuted(value);
            }
        }
    }

    /// <summary>Gets a value indicating whether nothing is heard of it, because it or everything is muted.</summary>
    [ObservableProperty]
    public partial bool IsSilent { get; private set; }

    /// <summary>Gets a value indicating whether the fader works.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; private set; } = true;

    /// <summary>Gets a value indicating whether the mute works.</summary>
    [ObservableProperty]
    public partial bool CanMute { get; private set; } = true;

    /// <summary>Gets what else there is to know, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>Gets or sets how loud it is now.</summary>
    [ObservableProperty]
    public partial double Peak { get; set; }

    /// <summary>Gets or sets a value indicating whether an app is dragged over it that would go here.</summary>
    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    /// <summary>
    /// Shows how things are now.
    /// </summary>
    /// <param name="isAllMuted">Whether everything is muted.</param>
    /// <param name="canChange">Whether the fader works.</param>
    /// <param name="canMute">Whether the mute works.</param>
    /// <param name="note">What else there is to know.</param>
    public void Refresh(bool isAllMuted, bool canChange = true, bool canMute = true, string? note = null)
    {
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(IsMuted));
        (IsSilent, CanChange, CanMute, Note) = (isAllMuted || IsMuted, canChange, canMute, note);
    }

    /// <summary>
    /// Shows these apps. The controls of those that stay are kept, and with them the keyboard's place.
    /// </summary>
    public void ShowApps(IReadOnlyList<MixerAppViewModel> apps)
    {
        for (var i = Apps.Count - 1; i >= 0; i--)
        {
            if (!apps.Contains(Apps[i]))
            {
                Apps.RemoveAt(i);
            }
        }

        for (var i = 0; i < apps.Count; i++)
        {
            var now = Apps.IndexOf(apps[i]);
            if (now < 0)
            {
                Apps.Insert(i, apps[i]);
            }
            else if (now != i)
            {
                Apps.Move(now, i);
            }
        }
    }
}
