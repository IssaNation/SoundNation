using System.Collections.Immutable;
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
    // The devices on which a part of the sound may be because of a profile, and whether calls and "You hear" can be among it.
    private ImmutableArray<string> Ours { get; init; } = [];

    private bool HasCalls { get; init; }

    private bool HasHearing { get; init; }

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

        var isOurs = current is not null && note?.Devices.Contains(current, StringComparer.OrdinalIgnoreCase) == true;

        // Windows is back already, or never went: it can stop in the middle, or the app can, and then a part of the sound is still away.
        var isBefore = current is not null && OutputSwitch.IsSame(note?.Before, current);
        var step = new ProfileOutputStep(Target: null, Before: null, IsBack: false, KeepsNote: false, !isOurs || note!.Calls == true, !isOurs || note!.Hearing == true)
        {
            Ours = isOurs || isBefore ? [.. note!.Devices.Distinct(StringComparer.OrdinalIgnoreCase)] : [],
            HasCalls = note?.Calls == true,
            HasHearing = note?.Hearing == true,
        };
        if (wanted is not null && canUse(wanted) && !(isBefore && OutputSwitch.IsSame(wanted, current)))
        {
            return OutputSwitch.IsSame(wanted, current)
                ? step with { KeepsNote = isOurs }
                : step with { Target = wanted, Before = isOurs ? note!.Before : current };
        }

        return note?.Before is { } before && (isOurs || isBefore) && canUse(before)
            ? step with { Target = before, IsBack = true, MayMoveCalls = note.Calls == true, MayMoveHearing = note.Hearing == true }
            : step;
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

        // What an earlier switch has left behind goes along too.
        var areCallsLeft = HasCalls && !areCallsAway && IsLeft(now.Communications);
        var isHearingLeft = HasHearing && IsLeft(hearing);
        if (IsBack)
        {
            return new(Target, !OutputSwitch.IsSame(now.Main, Target) || IsLeft(now.Console), areCallsLeft, isHearingLeft);
        }

        var plan = OutputSwitch.Plan(Target, now, hearing, areCallsAway: areCallsAway);
        return plan with { ChangesCommunications = areCallsLeft || (MayMoveCalls && plan.ChangesCommunications), ChangesHearing = isHearingLeft || (MayMoveHearing && plan.ChangesHearing) };

        bool IsLeft(string? id) => !OutputSwitch.IsSame(id, Target) && IsOurs(id);
    }

    /// <summary>
    /// Gets what to save before the switch to a profile's device, so that it can be taken back. Only what goes along may come back.
    /// </summary>
    /// <param name="plan">What the switch changes.</param>
    /// <param name="now">What Windows plays to now.</param>
    /// <param name="hearing">As for <see cref="Plan"/>.</param>
    public ProfileOutput ToNote(OutputSwitch plan, OutputDefaults now, string? hearing)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(now);
        return new()
        {
            Before = Before,
            To = Target,
            Left = Ours.RemoveAll(device => OutputSwitch.IsSame(device, Target)),

            // It can be on the new device already, if a switch was not done to its end.
            Calls = plan.ChangesCommunications || (HasCalls && IsOurs(now.Communications)),
            Hearing = plan.ChangesHearing || (HasHearing && IsOurs(hearing)),
        };
    }

    private bool IsOurs(string? id) => id is not null && Ours.Contains(id, StringComparer.OrdinalIgnoreCase);
}
