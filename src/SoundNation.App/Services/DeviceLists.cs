using SoundNation.App.Settings;
using SoundNation.Audio;
using SoundNation.Core.Localization;

namespace SoundNation.App.Services;

/// <summary>
/// One line in a list to choose a device from.
/// </summary>
/// <param name="Id">The device's ID, or <see langword="null"/> for no device.</param>
/// <param name="Name">What to show: the user's own name, or Windows'.</param>
/// <param name="Device">The device, or <see langword="null"/> for none and for one that is not connected.</param>
internal sealed record DeviceChoice(string? Id, string Name, AudioDeviceInfo? Device)
{
    /// <summary>Gets a value indicating whether this is a chosen device that is not connected now.</summary>
    public bool IsMissing => Id is not null && Device is null && !FollowsOutput;

    /// <summary>Gets a value indicating whether this is no device of its own, but whatever Windows plays to.</summary>
    public bool FollowsOutput { get; init; }

    /// <summary>Gets what Windows calls the device, or <see langword="null"/> for no device.</summary>
    public string? WindowsName { get; init; }

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// The PC's audio devices, kept up to date. Looking at them opens none.
/// </summary>
/// <remarks>On the UI thread only. The lists are empty until <see cref="Load"/> has been called.</remarks>
internal sealed class DeviceLists : IDisposable
{
    private readonly IAudioDeviceCatalog _catalog;
    private readonly SettingsService _settings;
    private readonly DeviceNames _names;
    private readonly UiRefresh _refresh;
    private Task? _loading;
    private bool _again;

    public DeviceLists(IAudioDeviceCatalog catalog, SettingsService settings, DeviceNames names)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(names);

        _catalog = catalog;
        _settings = settings;
        _names = names;
        _refresh = new(OnDevicesChanged);
        catalog.DevicesChanged += OnCatalogChanged;
    }

    /// <summary>Raised after the lists changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets a value indicating whether the lists have been read.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// Gets a value indicating whether Windows gave the lists at the last look. If not, they are empty, which does not mean
    /// that the devices are gone.
    /// </summary>
    public bool IsRead { get; private set; }

    /// <summary>Gets the devices that play.</summary>
    public IReadOnlyList<AudioDeviceInfo> Playback { get; private set; } = [];

    /// <summary>
    /// Gets the devices to hear something on: those that play, without the ones whose sound ends up in a microphone.
    /// </summary>
    public IEnumerable<AudioDeviceInfo> Outputs =>
        Playback.Where(device => !KnownCables.FeedsMicrophone(device) && !IsSame(device.Id, _settings.Current.Audio.Others?.DeviceId));

    /// <summary>Gets the devices that record.</summary>
    public IReadOnlyList<AudioDeviceInfo> Recording { get; private set; } = [];

    /// <summary>
    /// Reads the lists in the background. Call it when a page needs them; from then on they stay up to date.
    /// </summary>
    /// <returns>A task that completes when they were read.</returns>
    public Task Load()
    {
        if (_loading is { IsCompleted: false })
        {
            // Plugging in a headset raises several events in a row; one more look is enough for all.
            _again = true;
            return _loading;
        }

        return _loading = LoadAsync();
    }

    /// <summary>
    /// Gets what a user can choose for a role: none, every device that fits, and the chosen one also when it
    /// is not connected.
    /// </summary>
    /// <param name="role">The role.</param>
    public IReadOnlyList<DeviceChoice> GetChoices(EndpointRole role)
    {
        var audio = _settings.Current.Audio;
        var (devices, chosen) = role switch
        {
            EndpointRole.Me => (Playback, audio.Me),
            EndpointRole.Others => (Playback, audio.Others),
            EndpointRole.Microphone => (Recording, audio.Microphone),
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown device."),
        };
        var choices = new List<DeviceChoice> { new(null, Texts.Device_None, null) };
        if (role == EndpointRole.Me)
        {
            choices.Add(new("", Texts.Device_SameAsOutput, null) { FollowsOutput = true });
        }

        choices.AddRange(devices.Select(device => new DeviceChoice(device.Id, _names.Of(device.Id, device.Name), device) { WindowsName = device.Name }));
        if (chosen?.DeviceId is { Length: > 0 } id && !choices.Exists(choice => IsSame(choice.Id, id)))
        {
            // Before the first look nobody knows whether it is there.
            var windowsName = chosen.Name ?? Texts.Device_Unknown;
            var name = _names.Of(id, windowsName);
            choices.Add(new(id, IsLoaded ? Texts.Device_Absent.With(name) : name, null) { WindowsName = windowsName });
        }

        return choices;
    }

    /// <summary>
    /// Gets the line for the device that is chosen for a role.
    /// </summary>
    /// <param name="role">The role.</param>
    public DeviceChoice GetChosen(EndpointRole role)
    {
        var audio = _settings.Current.Audio;
        var id = (role switch
        {
            EndpointRole.Me => audio.Me,
            EndpointRole.Others => audio.Others,
            _ => audio.Microphone,
        })?.DeviceId;
        var choices = GetChoices(role);
        if (role == EndpointRole.Me && audio.MeFollowsOutput == true)
        {
            return choices.First(choice => choice.FollowsOutput);
        }

        return choices.FirstOrDefault(choice => !choice.FollowsOutput && IsSame(choice.Id, id)) ?? choices[0];
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _catalog.DevicesChanged -= OnCatalogChanged;
        _refresh.Dispose();
    }

    // Windows does not always write an ID in the same case.
    private static bool IsSame(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private async Task LoadAsync()
    {
        do
        {
            _again = false;

            // Each device takes a round trip to Windows' audio service.
            var read = await Task.Run(_catalog.TryEnumerate);
            var devices = read ?? [];
            IsRead = read is not null;
            Playback = [.. devices.Where(device => device.Direction == AudioDeviceDirection.Render)];
            Recording = [.. devices.Where(device => device.Direction == AudioDeviceDirection.Capture)];
            IsLoaded = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        while (_again);
    }

    private void OnCatalogChanged(object? sender, EventArgs e) => _refresh.Request();

    private void OnDevicesChanged()
    {
        if (_loading is not null)
        {
            _ = Load();
        }
    }
}
