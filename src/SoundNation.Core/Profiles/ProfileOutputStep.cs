using System.Collections.Immutable;
using SoundNation.Core.Outputs;

namespace SoundNation.Core.Profiles;

/// <summary>
/// What to do with the output after a profile went on or off.
/// </summary>
public sealed record ProfileOutputStep
{
    /// <summary>Gets what to switch, or <see langword="null"/> to leave everything where it is.</summary>
    public OutputSwitch? Switch { get; private init; }

    /// <summary>Gets a value indicating whether the switch takes back what profiles did.</summary>
    public bool IsBack { get; private init; }

    /// <summary>
    /// Gets what to note in the settings, or <see langword="null"/> if there is nothing to take back. It has to be on the disk before the
    /// switch, unless that takes back what is noted already.
    /// </summary>
    public ProfileOutput? Note { get; private init; }

    /// <summary>
    /// Finds it. What profiles did is taken back only as long as Windows still plays to a device of theirs; else the user has chosen another
    /// one. The same question after only the note was saved has the same answer.
    /// </summary>
    /// <remarks>
    /// Calls and "You hear" go to the device of a profile if they are on the one that is left. If that is one of a profile too, they are there
    /// because of it, or the user has put them there, and then they stay.
    /// </remarks>
    /// <param name="note">What profiles did before, if anything.</param>
    /// <param name="wanted">The ID of the device of the profile that is on, or <see langword="null"/> if it has none.</param>
    /// <param name="now">What Windows plays to now.</param>
    /// <param name="hearing">The ID of the device the user hears SoundNation on, or <see langword="null"/> for none.</param>
    /// <param name="areCallsAway">As for <see cref="OutputSwitch.Plan"/>.</param>
    /// <param name="canUse">Tells whether a device is connected and can be switched to.</param>
    public static ProfileOutputStep Find(
        ProfileOutput? note, string? wanted, OutputDefaults now, string? hearing, bool areCallsAway, Func<string, bool> canUse)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(canUse);

        note = note?.Keep(now, hearing);
        if (wanted is not null && canUse(wanted) && !(note is not null && OutputSwitch.IsSame(wanted, note.Before)))
        {
            return SwitchTo(wanted);
        }

        if (note?.Before is not { } before || !canUse(before))
        {
            return new();
        }

        // Windows may be back already: it can stop in the middle, or the app can, and then a part of the sound is still away.
        var back = AddLeft(new(before, ChangesMain: !OutputSwitch.IsSame(now.Main, before), ChangesCommunications: false, ChangesHearing: false));
        return ChangesAny(back) ? new() { Switch = back, IsBack = true, Note = note } : new();

        ProfileOutputStep SwitchTo(string target)
        {
            var isOurs = note is not null && ProfileOutput.Has(note.Main, now.Main);
            if (!isOurs && OutputSwitch.IsSame(now.Main, target))
            {
                // It is there anyway, so it stays there afterwards.
                return new();
            }

            var plan = OutputSwitch.Plan(target, now, hearing, areCallsAway: areCallsAway);
            plan = AddLeft(isOurs ? plan with { ChangesCommunications = false, ChangesHearing = false } : plan);
            return new()
            {
                Switch = ChangesAny(plan) ? plan : null,
                Note = new()
                {
                    Before = isOurs ? note!.Before : now.Main,
                    To = target,
                    Main = Add(note?.Main, plan.ChangesMain),
                    Calls = Add(note?.Calls, plan.ChangesCommunications),
                    Hearing = Add(note?.Hearing, plan.ChangesHearing),
                },
            };

            ImmutableArray<string> Add(ImmutableArray<string>? devices, bool isMoving) => isMoving ? [.. devices ?? [], target] : devices ?? [];
        }

        // What an earlier switch has left behind goes along too.
        OutputSwitch AddLeft(OutputSwitch plan)
        {
            return plan with
            {
                ChangesMain = plan.ChangesMain || IsLeft(note?.Main, now.Console),
                ChangesCommunications = plan.ChangesCommunications || (!areCallsAway && IsLeft(note?.Calls, now.Communications)),
                ChangesHearing = plan.ChangesHearing || IsLeft(note?.Hearing, hearing),
            };

            bool IsLeft(ImmutableArray<string>? devices, string? device) => devices is { } ours && ProfileOutput.Has(ours, device) && !OutputSwitch.IsSame(device, plan.Target);
        }

        static bool ChangesAny(OutputSwitch plan) => plan.ChangesMain || plan.ChangesCommunications || plan.ChangesHearing;
    }
}
