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
    // The devices that a profile switched to, of which Windows plays to one now or did until a moment ago.
    private string? To { get; init; }

    private string? Left { get; init; }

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

        var isOurs = current is not null && (OutputSwitch.IsSame(note?.To, current) || OutputSwitch.IsSame(note?.Left, current));
        var (mayMoveCalls, mayMoveHearing) = isOurs ? (note!.Calls == true, note.Hearing == true) : (true, true);
        if (wanted is not null && canUse(wanted))
        {
            return OutputSwitch.IsSame(wanted, current)
                ? new(Target: null, Before: null, IsBack: false, KeepsNote: isOurs, mayMoveCalls, mayMoveHearing)
                : new(wanted, isOurs ? note!.Before : current, IsBack: false, KeepsNote: false, mayMoveCalls, mayMoveHearing) { Left = isOurs ? current : null };
        }

        // Also if Windows is back already, or never went: it can stop in the middle, or the app can, and then only a part of the sound is here.
        return note?.Before is { } before && (isOurs || OutputSwitch.IsSame(before, current)) && canUse(before)
            ? new(before, Before: null, IsBack: true, KeepsNote: false, note.Calls == true, note.Hearing == true) { To = note.To, Left = note.Left }
            : new(Target: null, Before: null, IsBack: false, KeepsNote: false, mayMoveCalls, mayMoveHearing);
    }

    /// <summary>
    /// Finds what the switch to <see cref="Target"/> changes.
    /// </summary>
    /// <param name="now">What Windows plays to now.</param>
    /// <param name="hearing">The ID of the device the user hears SoundNation on, or <see langword="null"/> for none.</param>
    /// <param name="areCallsAway">As for <see cref="OutputSwitch.Plan"/>.</param>
    public OutputSwitch Plan(OutputDefaults now, string? hearing, bool areCallsAway)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (Target is null)
        {
            throw new InvalidOperationException("There is nothing to switch to.");
        }

        var plan = IsBack
            ? new(Target, !OutputSwitch.IsSame(now.Main, Target) || IsToTakeBack(now.Console), !areCallsAway && IsToTakeBack(now.Communications), IsToTakeBack(hearing))
            : OutputSwitch.Plan(Target, now, hearing, areCallsAway: areCallsAway);
        return plan with { ChangesCommunications = plan.ChangesCommunications && MayMoveCalls, ChangesHearing = plan.ChangesHearing && MayMoveHearing };

        bool IsToTakeBack(string? id) => id is not null && !OutputSwitch.IsSame(id, Target) && (OutputSwitch.IsSame(id, To) || OutputSwitch.IsSame(id, Left));
    }

    /// <summary>
    /// Gets what to save before the switch to a profile's device, so that it can be taken back.
    /// </summary>
    /// <param name="plan">What the switch changes: only that may come back.</param>
    public ProfileOutput ToNote(OutputSwitch plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new() { Before = Before, To = Target, Left = Left, Calls = plan.ChangesCommunications, Hearing = plan.ChangesHearing };
    }
}
