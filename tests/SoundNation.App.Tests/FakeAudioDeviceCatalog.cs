using SoundNation.Audio;

namespace SoundNation.App.Tests;

/// <summary>
/// A device catalog with a fixed list, so UI tests never touch audio hardware.
/// </summary>
internal sealed class FakeAudioDeviceCatalog(params AudioDeviceInfo[] devices) : IAudioDeviceCatalog
{
    public event EventHandler? DevicesChanged;

    public IReadOnlyList<AudioDeviceInfo> Devices { get; set; } = devices;

    public int EnumerateCalls { get; private set; }

    public IReadOnlyList<AudioDeviceInfo> Enumerate()
    {
        EnumerateCalls++;
        return Devices;
    }

    public void RaiseDevicesChanged() => DevicesChanged?.Invoke(this, EventArgs.Empty);
}
