using NAudio.CoreAudioApi;
using SoundNation.Audio;
using SoundNation.Core.Outputs;

namespace SoundNation.Lab;

/// <summary>
/// Moves Windows' defaults to another device, and back. It knows Windows only by what it is given, so that the tests can play Windows.
/// </summary>
/// <param name="target">The ID of the device to move to.</param>
/// <param name="before">What Windows plays to now.</param>
/// <param name="read">Reads what Windows plays to.</param>
/// <param name="change">Changes some of the defaults.</param>
internal sealed class OutputTrial(string target, OutputDefaults before, Func<OutputDefaults?> read, Action<string, IReadOnlyList<Role>> change)
{
    // The way back can be asked for by the end of the trial and by the closing of its window at the same time.
    private readonly Lock _gate = new();
    private readonly OutputSwitch _plan = OutputSwitch.Plan(target, before, hearing: null);
    private readonly List<Role> _changedByOthers = [];
    private bool _isMoved;

    /// <summary>Gets a value indicating whether Windows took the device for all that had to move, and left the rest.</summary>
    public bool IsTaken { get; private set; }

    /// <summary>Gets a value indicating whether Windows was seen to play to the devices from before again, all three.</summary>
    public bool IsRestored { get; private set; }

    /// <summary>Gets what somebody else changed during the trial. It is left as it is.</summary>
    public IReadOnlyList<Role> ChangedByOthers => _changedByOthers;

    private IReadOnlyList<Role> Roles => _plan.ChangesCommunications ? [Role.Console, Role.Multimedia, Role.Communications] : [Role.Console, Role.Multimedia];

    /// <summary>
    /// Finds why the trial must not run.
    /// </summary>
    /// <param name="target">The ID of the device to move to.</param>
    /// <param name="devices">The connected devices.</param>
    /// <param name="before">What Windows plays to now, or <see langword="null"/> if it does not say.</param>
    /// <returns>The reason, or <see langword="null"/> if it may.</returns>
    public static string? FindRefusal(string target, IEnumerable<AudioDeviceInfo> devices, OutputDefaults? before)
    {
        var device = devices.FirstOrDefault(device => device.Direction == AudioDeviceDirection.Render && OutputSwitch.IsSame(device.Id, target));
        return device is null ? "this device is not connected."
            : KnownCables.FeedsMicrophone(device) ? "what plays on this device comes out of a microphone, so others could hear every program on this PC."
            : before?.Main is null ? "Windows has no default device, or does not say which, so it could not be put back."
            : !OutputSwitch.IsSame(before.Main, before.Console) ? "the devices for multimedia and console differ, which SoundNation never does."
            : OutputSwitch.IsSame(before.Main, target) ? "this device is the default already."
            : null;
    }

    /// <summary>
    /// Moves the defaults, those that SoundNation would, and looks whether Windows did it.
    /// </summary>
    public void Move()
    {
        lock (_gate)
        {
            _isMoved = true;
            change(target, Roles);
            IsTaken = read() is { } now && Enum.GetValues<Role>().All(role => OutputSwitch.IsSame(Get(now, role), Roles.Contains(role) ? target : Get(before, role)));
        }
    }

    /// <summary>
    /// Puts back what still has the device of the trial, and looks whether everything is as it was. Only the first call does anything.
    /// </summary>
    public void Restore()
    {
        lock (_gate)
        {
            if (!_isMoved)
            {
                return;
            }

            _isMoved = false;
            var now = read();
            foreach (var role in Roles)
            {
                // If Windows does not say, it is better to put it back than to leave the sound where nobody may hear it.
                if (now is null || OutputSwitch.IsSame(Get(now, role), target))
                {
                    // Each on its own: Windows may refuse one of them.
                    change(Get(before, role)!, [role]);
                }
                else if (!OutputSwitch.IsSame(Get(now, role), Get(before, role)))
                {
                    _changedByOthers.Add(role);
                }
            }

            IsRestored = read() is { } after && Enum.GetValues<Role>().All(role => OutputSwitch.IsSame(Get(after, role), Get(before, role)));
        }
    }

    private static string? Get(OutputDefaults defaults, Role role) => role switch
    {
        Role.Console => defaults.Console,
        Role.Multimedia => defaults.Main,
        _ => defaults.Communications,
    };
}
