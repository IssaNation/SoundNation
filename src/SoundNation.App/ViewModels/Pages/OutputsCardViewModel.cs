using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoundNation.App.Hotkeys;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The devices the user switches between, on the Devices page.
/// </summary>
/// <remarks>It follows the services only between <see cref="Open"/> and <see cref="Close"/>.</remarks>
internal sealed partial class OutputsCardViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public OutputsCardViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets the devices in the user's order. A row stays the same one while its device is in it.</summary>
    public ObservableCollection<OutputRow> Rows { get; } = [];

    /// <summary>Gets a value indicating whether to say what the list is for.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Gets the devices that can be added.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd))]
    public partial IReadOnlyList<AudioDeviceInfo> More { get; private set; } = [];

    public bool CanAdd => More.Count > 0;

    /// <summary>Gets or sets a value indicating whether to switch by the order when a device comes or goes.</summary>
    public bool IsFollowed
    {
        get => _services.Settings.Current.Outputs.IsFollowed;
        set
        {
            if (value != IsFollowed)
            {
                _services.Settings.Save(settings => settings with { Outputs = settings.Outputs with { Followed = value } });
            }
        }
    }

    /// <summary>Gets the hotkey that switches, as a sentence.</summary>
    public string HotkeyLine => _services.Hotkeys.Get(HotkeyAction.SwitchOutput) is { } hotkey
        ? Texts.Outputs_HotkeyIs.With(HotkeyText.Format(hotkey.Chord))
        : Texts.Outputs_NoHotkey;

    /// <summary>Gets which other programs may switch too, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? OtherAppsNote { get; private set; }

    /// <summary>
    /// Begins to follow the services.
    /// </summary>
    public void Open()
    {
        _services.Outputs.Changed += OnChanged;
        _services.Hotkeys.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
    }

    /// <summary>
    /// Lets go of the services.
    /// </summary>
    public void Close()
    {
        _services.Outputs.Changed -= OnChanged;
        _services.Hotkeys.Changed -= OnChanged;
    }

    /// <summary>Gets the name to show for a device that can be added.</summary>
    public string NameOf(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return _services.DeviceNames.Of(device.Id, device.Name);
    }

    public void Add(AudioDeviceInfo device) => _services.Outputs.Add(device);

    public void Remove(OutputRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _services.Outputs.Remove(row.Entry.Id);
    }

    /// <param name="row">The device.</param>
    /// <param name="step">-1 for up, 1 for down.</param>
    public void Move(OutputRow row, int step)
    {
        ArgumentNullException.ThrowIfNull(row);
        _services.Outputs.Move(row.Entry.Id, step);
    }

    public Task RenameAsync(OutputRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return DeviceNameDialog.ShowAsync(_services, row.Entry.Id, row.Entry.WindowsName);
    }

    [RelayCommand]
    private void Use(OutputRow row) => _services.Outputs.SwitchTo(row.Entry.Id, OutputReason.Page);

    [RelayCommand]
    private void OpenHotkeys() => _services.NavigateTo(AppPage.Hotkeys);

    private void OnChanged(object? sender, EventArgs e)
    {
        var entries = _services.Outputs.GetOrder();
        foreach (var gone in Rows.Where(row => !entries.Any(entry => entry.Id == row.Entry.Id)).ToList())
        {
            Rows.Remove(gone);
        }

        for (var index = 0; index < entries.Count; index++)
        {
            var row = Rows.FirstOrDefault(row => row.Entry.Id == entries[index].Id);
            if (row is null)
            {
                Rows.Insert(index, new(entries[index]));
            }
            else
            {
                row.Entry = entries[index];
                if (Rows.IndexOf(row) is var before && before != index)
                {
                    Rows.Move(before, index);
                }
            }
        }

        IsEmpty = Rows.Count == 0;
        More = [.. _services.Outputs.GetMore()];
        OtherAppsNote = OtherAudioApps.Describe(_services.Devices.Playback);
        OnPropertyChanged(nameof(IsFollowed));
        OnPropertyChanged(nameof(HotkeyLine));
    }
}

/// <summary>
/// One device of the user's order on the page.
/// </summary>
internal sealed partial class OutputRow(OutputEntry entry) : ObservableObject
{
    /// <summary>Gets or sets the device as it is now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(StateText), nameof(IsInUse), nameof(CanUse), nameof(UseName), nameof(MoreName))]
    public partial OutputEntry Entry { get; set; } = entry;

    public string Name => Entry.Name;

    /// <summary>Gets why it cannot be switched to, or that it is used, or <see langword="null"/>.</summary>
    public string? StateText => Entry.State switch
    {
        OutputState.InUse => Texts.Outputs_InUse,
        OutputState.Absent => Texts.Outputs_Absent,
        OutputState.ForOthers => Texts.Outputs_ForOthers,
        _ => null,
    };

    public bool IsInUse => Entry.State == OutputState.InUse;

    public bool CanUse => Entry.State == OutputState.Ready;

    public string UseName => Texts.Outputs_UseNamed.With(Name);

    public string MoreName => Texts.Outputs_MoreFor.With(Name);
}
