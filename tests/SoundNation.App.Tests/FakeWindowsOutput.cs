using SoundNation.Audio;
using SoundNation.Core.Outputs;

namespace SoundNation.App.Tests;

/// <summary>
/// Windows' default devices, among those of the fake catalog. It tells the app of a change, as Windows does.
/// </summary>
internal sealed class FakeWindowsOutput(FakeAudioDeviceCatalog catalog) : IWindowsOutput
{
    /// <summary>Gets what was asked for so far.</summary>
    public List<(string Id, bool Main, bool Communications)> Changes { get; } = [];

    /// <summary>Gets or sets the device for calls. It is the default one unless set.</summary>
    public string? Communications
    {
        get => catalog.Devices.FirstOrDefault(IsForCalls)?.Id ?? Main;
        set => catalog.Devices = [.. catalog.Devices.Select(device => device with { IsDefaultForCalls = IsPlayback(device) && device.Id == value })];
    }

    /// <summary>Gets the default device.</summary>
    public string? Main => catalog.Devices.FirstOrDefault(IsMain)?.Id;

    /// <summary>Gets or sets a value indicating whether Windows does not do what it is asked to.</summary>
    public bool Refuses { get; set; }

    /// <summary>Gets or sets a value indicating whether Windows does not even say what it uses.</summary>
    public bool IsSilent { get; set; }

    /// <summary>Gets or sets how many of the next looks get no answer.</summary>
    public int FailingReads { get; set; }

    /// <summary>Gets or sets what a change waits for.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Gets or sets what a look waits for.</summary>
    public TaskCompletionSource? HoldRead { get; set; }

    /// <summary>Gets or sets what completes when a look begins.</summary>
    public TaskCompletionSource? Reading { get; set; }

    /// <summary>Gets or sets a value indicating whether the news of a change is not told, because it comes later.</summary>
    public bool IsNewsLate { get; set; }

    /// <summary>Gets or sets what Windows has instead after a change, for one that it did in part.</summary>
    public Func<OutputDefaults, OutputDefaults>? AfterChange { get; set; }

    public OutputDefaults? Read()
    {
        Reading?.TrySetResult();
        HoldRead?.Task.Wait(TimeSpan.FromSeconds(20));
        if (FailingReads > 0)
        {
            FailingReads--;
            return null;
        }

        var defaults = new OutputDefaults(Main, Communications);
        return IsSilent ? null : Changes.Count > 0 && AfterChange is { } after ? after(defaults) : defaults;
    }

    public void Change(string id, bool main, bool communications)
    {
        Changes.Add((id, main, communications));
        Hold?.Task.Wait(TimeSpan.FromSeconds(20));
        if (Refuses)
        {
            return;
        }

        var calls = communications ? id : Communications;
        if (main)
        {
            catalog.Devices = [.. catalog.Devices.Select(device => IsPlayback(device) ? device with { IsDefault = device.Id == id } : device)];
        }

        Communications = calls;
        if (!IsNewsLate)
        {
            catalog.RaiseDevicesChanged();
        }
    }

    private static bool IsPlayback(AudioDeviceInfo device) => device.Direction == AudioDeviceDirection.Render;

    private static bool IsMain(AudioDeviceInfo device) => IsPlayback(device) && device.IsDefault;

    private static bool IsForCalls(AudioDeviceInfo device) => IsPlayback(device) && device.IsDefaultForCalls;
}
