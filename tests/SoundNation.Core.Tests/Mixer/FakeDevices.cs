using System.Collections.Concurrent;
using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>
/// The devices that Windows has for programs, as they were found to behave: one for each program file and role, shared by all of its processes, there
/// also when it has ended. It can only be asked about a process that has sound, and takes no device that is not connected.
/// </summary>
internal sealed class FakeDevices : IAppDevices
{
    private readonly ConcurrentDictionary<(string Program, AppDeviceRole Role), string> _stored = [];

    /// <summary>Gets the devices that are connected.</summary>
    public HashSet<string> Connected { get; } = ["Speakers", "Headset", "Monitor"];

    /// <summary>Gets or sets what tells whether a process has sound and is of that program.</summary>
    public Func<uint, string, bool> HasSound { get; set; } = (_, _) => true;

    /// <summary>Gets or sets what tells whether Windows refuses to say what a program has for a kind of sound.</summary>
    public Func<string, AppDeviceRole, bool> IsSilent { get; set; } = (_, _) => false;

    /// <summary>Gets or sets what tells whether Windows refuses to set something.</summary>
    public Func<AppDeviceRole, bool> Refuses { get; set; } = _ => false;

    /// <summary>Gets or sets what is called when SoundNation sets a device: before it and after it.</summary>
    public Action<string, AppDeviceRole, string, bool> OnSet { get; set; } = (_, _, _, _) => { };

    /// <summary>Gets or sets what is called when the device of a program has changed.</summary>
    public Action<string> OnChanged { get; set; } = _ => { };

    /// <summary>Gets or sets a value indicating whether Windows writes the IDs in another way than it got them.</summary>
    public bool IsShouting { get; set; }

    /// <summary>Gets how often SoundNation set a device.</summary>
    public int SetCount { get; private set; }

    /// <summary>Gets what a program has, for all three roles.</summary>
    public string[] this[string program] => [.. Enum.GetValues<AppDeviceRole>().Select(role => Stored(program, role))];

    public string Stored(string program, AppDeviceRole role) => _stored.GetValueOrDefault((program, role), "");

    /// <summary>The user chooses a device in Windows, or another program does.</summary>
    public void SetOutside(string program, AppDeviceRole role, string device)
    {
        _stored[(program, role)] = device;
        OnChanged(program);
    }

    public string? ReadDevice(uint processId, string program, AppDeviceRole role) =>
        !HasSound(processId, program) || IsSilent(program, role) ? null : IsShouting ? Stored(program, role).ToUpperInvariant() : Stored(program, role);

    public bool SetDevice(uint processId, string program, AppDeviceRole role, string deviceId)
    {
        OnSet(program, role, deviceId, false);
        if (!HasSound(processId, program) || Refuses(role) || (deviceId.Length > 0 && !CanPlayOn(deviceId)))
        {
            return false;
        }

        _stored[(program, role)] = deviceId;
        SetCount++;
        OnSet(program, role, deviceId, true);
        OnChanged(program);
        return true;
    }

    public bool CanPlayOn(string deviceId) => Connected.Contains(deviceId, StringComparer.OrdinalIgnoreCase);

    public bool IsDefault(string deviceId) => deviceId == "Speakers";

    public string? FindName(string deviceId) => $"The {deviceId}";
}
