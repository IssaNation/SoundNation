using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>What an app of the mixer can be dropped on.</summary>
internal interface IMixerDropTarget
{
    /// <summary>Gets or sets a value indicating whether an app is dragged over it that would go here.</summary>
    bool IsDropTarget { get; set; }
}

/// <summary>
/// A device to drop an app on.
/// </summary>
/// <param name="device">The device.</param>
internal sealed partial class MixerDropDevice(DeviceChoice device) : ViewModelBase, IMixerDropTarget
{
    public string? Id => device.Id;

    public string Name => device.Name;

    /// <inheritdoc/>
    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }
}
