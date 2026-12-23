using SoundNation.Core.Outputs;

namespace SoundNation.Core.Profiles;

/// <summary>
/// What to do with the output after a profile went on or off.
/// </summary>
/// <param name="Target">The ID of the device to switch to, or <see langword="null"/> to leave everything where it is.</param>
/// <param name="Before">The ID of the device to come back to later, if <paramref name="Target"/> is the device of a profile.</param>
/// <param name="IsBack">Whether the switch takes back what a profile did. After it there is nothing to note.</param>
/// <param name="KeepsNote">Whether what is noted already stays true. Otherwise it is over, or a new note takes its place.</param>
/// <param name="MayMoveCalls">Whether calls may go with it.</param>
/// <param name="MayMoveHearing">Whether what the user hears of SoundNation may go with it.</param>
public sealed record ProfileOutputStep(string? Target, string? Before, bool IsBack, bool KeepsNote, bool MayMoveCalls, bool MayMoveHearing)
{
    /// <summary>
    /// Finds it. A profile's switch is taken back only as long as Windows still plays to its device; else the user has chosen another one.
    /// </summary>
    /// <remarks>Calls and "You hear" stay where they are if they did not go along the first time, although they are on the same device by now.</remarks>
    /// <param name="note">What a profile did before, if anything.</param>
    /// <param name="wanted">The ID of the device of the profile that has gone on, or <see langword="null"/> if it has none.</param>
    /// <param name="current">The ID of the device Windows plays to.</param>
    /// <param name="canUse">Tells whether a device is connected and can be switched to.</param>
    public static ProfileOutputStep Find(ProfileOutput? note, string? wanted, string? current, Func<string, bool> canUse)
    {
        ArgumentNullException.ThrowIfNull(canUse);

        var isOurs = note?.To is not null && OutputSwitch.IsSame(note.To, current);
        var (mayMoveCalls, mayMoveHearing) = isOurs ? (note!.Calls == true, note.Hearing == true) : (true, true);
        if (wanted is not null && canUse(wanted))
        {
            return OutputSwitch.IsSame(wanted, current)
                ? new(Target: null, Before: null, IsBack: false, KeepsNote: isOurs, mayMoveCalls, mayMoveHearing)
                : new(wanted, isOurs ? note!.Before : current, IsBack: false, KeepsNote: false, mayMoveCalls, mayMoveHearing);
        }

        return isOurs && note!.Before is { } before && !OutputSwitch.IsSame(before, current) && canUse(before)
            ? new(before, Before: null, IsBack: true, KeepsNote: false, mayMoveCalls, mayMoveHearing)
            : new(Target: null, Before: null, IsBack: false, KeepsNote: false, mayMoveCalls, mayMoveHearing);
    }
}
