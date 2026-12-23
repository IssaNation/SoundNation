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
/// <param name="pause">Waits a moment before another try. When its window is closed, Windows gives a program five seconds in all.</param>
internal sealed class OutputTrial(string target, OutputDefaults before, Func<OutputDefaults?> read, Action<string, IReadOnlyList<Role>> change, Action pause)
{
    private const int Tries = 5;

    // The way back can be asked for by the end of the trial and by the closing of its window at the same time.
    private readonly Lock _gate = new();
    private readonly OutputSwitch _plan = OutputSwitch.Plan(target, before, hearing: null);
    private readonly List<Role> _changedByOthers = [];
    private bool _isMoved;
    private bool _isOver;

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
    /// Moves the defaults, those that SoundNation would, and looks whether Windows did it. Not after <see cref="Restore"/>.
    /// </summary>
    public void Move()
    {
        lock (_gate)
        {
            if (_isOver)
            {
                return;
            }

            _isMoved = true;
            change(target, Roles);
            IsTaken = read() is { } now && Enum.GetValues<Role>().All(role => OutputSwitch.IsSame(Get(now, role), Roles.Contains(role) ? target : Get(before, role)));
        }
    }

    /// <summary>
    /// Puts back what still has the device of the trial, and looks whether everything is as it was. Only the first call does anything, and after
    /// it no move begins.
    /// </summary>
    public void Restore()
    {
        lock (_gate)
        {
            _isOver = true;
            if (!_isMoved)
            {
                return;
            }

            _isMoved = false;
            var open = Roles.ToList();
            for (var tries = Tries; tries > 0 && open.Count > 0; tries--)
            {
                if (tries < Tries)
                {
                    pause();
                }

                // Each on its own, and with a look right before: Windows may refuse one of them, and somebody may choose another device meanwhile.
                open.RemoveAll(role => PutBack(role, isLastTry: tries == 1));
            }

            IsRestored = ReadSafely() is { } after && Enum.GetValues<Role>().All(role => OutputSwitch.IsSame(Get(after, role), Get(before, role)));
        }
    }

    // Returns whether nothing is left to do for it.
    private bool PutBack(Role role, bool isLastTry)
    {
        var now = ReadSafely();
        if (now is not null && !OutputSwitch.IsSame(Get(now, role), target))
        {
            if (!OutputSwitch.IsSame(Get(now, role), Get(before, role)))
            {
                _changedByOthers.Add(role);
            }

            return true;
        }

        // If Windows never says, it is better to put it back than to leave the sound where nobody may hear it.
        if (now is not null || isLastTry)
        {
            try
            {
                change(Get(before, role)!, [role]);
            }
            catch (Exception)
            {
                // What counts is what Windows has afterwards, and the others come next.
            }
        }

        return ReadSafely() is { } after && OutputSwitch.IsSame(Get(after, role), Get(before, role));
    }

    private OutputDefaults? ReadSafely()
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? Get(OutputDefaults defaults, Role role) => role switch
    {
        Role.Console => defaults.Console,
        Role.Multimedia => defaults.Main,
        _ => defaults.Communications,
    };
}
