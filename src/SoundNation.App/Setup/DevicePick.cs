using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.Setup;

/// <summary>
/// A device the user picks from a list, which nothing uses or saves by itself.
/// </summary>
/// <param name="changed">Called when another device is picked, or the picked one comes or goes.</param>
internal sealed partial class DevicePick(Action changed) : ViewModelBase
{
    // What counts. The list on the screen loses its selection for a moment whenever its lines change.
    private DeviceChoice? _picked;
    private bool _isRefreshing;

    /// <summary>Gets the devices to choose from.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DeviceChoice> Choices { get; private set; } = [];

    /// <summary>Gets or sets the line that is selected in the list.</summary>
    [ObservableProperty]
    public partial DeviceChoice? Chosen { get; set; }

    /// <summary>Gets a value indicating whether a device is picked, connected or not.</summary>
    public bool HasDevice => _picked is not null;

    /// <summary>Gets the picked device, or <see langword="null"/> if there is none or it is not connected.</summary>
    public AudioDeviceInfo? Device => _picked?.Device;

    /// <summary>Gets the name of the picked device, also when it is not connected.</summary>
    public string? Name { get; private set; }

    /// <summary>
    /// Begins again with a device that was chosen earlier, or none.
    /// </summary>
    public void Reset(AudioDeviceChoice? saved)
    {
        Name = null;
        if (saved?.DeviceId is { Length: > 0 } id)
        {
            // Before the first look nobody knows whether it is there.
            Name = saved.Name ?? Texts.Device_Unknown;
            var choice = new DeviceChoice(id, Name, null);
            Show([choice], choice);
        }
        else
        {
            Show([], null);
        }
    }

    /// <summary>
    /// Shows the devices there are now. The picked one stays, also when it is not connected.
    /// </summary>
    /// <param name="devices">The devices.</param>
    /// <param name="suggestion">Which of them to pick if none is.</param>
    public void Refresh(IReadOnlyList<AudioDeviceInfo> devices, AudioDeviceInfo? suggestion = null)
    {
        var choices = devices.Select(device => new DeviceChoice(device.Id, device.Name, device)).ToList();
        var id = _picked?.Id ?? suggestion?.Id;
        var picked = choices.Find(choice => IsSame(choice.Id, id));
        if (picked is null && _picked is not null)
        {
            picked = new(id, Texts.Device_Absent.With(Name), null);
            choices.Add(picked);
        }

        Show(choices, picked);
    }

    /// <summary>
    /// Gets the picked device for the settings.
    /// </summary>
    public AudioDeviceChoice? ToSetting() => _picked is null ? null : new() { DeviceId = _picked.Id, Name = Name };

    // Windows does not always write an ID in the same case.
    internal static bool IsSame(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private void Show(IReadOnlyList<DeviceChoice> choices, DeviceChoice? picked)
    {
        _isRefreshing = true;
        if (!choices.SequenceEqual(Choices))
        {
            Choices = choices;
        }

        Chosen = picked;
        _isRefreshing = false;
        Pick(picked);
    }

    private void Pick(DeviceChoice? choice)
    {
        // Its format can change just because it was opened, as with a Bluetooth headset. That is not another device.
        var isOther = !IsSame(choice?.Id, _picked?.Id) || choice?.IsMissing != _picked?.IsMissing;
        _picked = choice;
        Name = choice?.Device?.Name ?? Name;
        if (isOther)
        {
            changed();
        }
    }

    partial void OnChosenChanged(DeviceChoice? value)
    {
        if (!_isRefreshing && value is not null)
        {
            Pick(value);
        }
    }
}
