namespace SoundNation.Audio;

/// <summary>
/// What a <see cref="CableRouteTest"/> found out.
/// </summary>
public enum CableRouteOutcome
{
    /// <summary>The tone came out at the other end.</summary>
    Heard,

    /// <summary>The other end was recorded, but the tone was not in it.</summary>
    Silent,

    /// <summary>The device is no known cable with exactly one recording end, so the user has to choose that end.</summary>
    OtherEndNotFound,

    /// <summary>The other end could not be recorded; <see cref="CableRouteResult.Problem"/> says why.</summary>
    CouldNotRecord,

    /// <summary>The device others hear does not run; <see cref="CableRouteResult.Problem"/> says why.</summary>
    OthersNotRunning,

    /// <summary>One of the two devices changed or went away during the test.</summary>
    DevicesChanged,
}

/// <summary>
/// The result of a <see cref="CableRouteTest"/>.
/// </summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Problem">Why a device could not be used, or <see cref="EndpointProblem.None"/>.</param>
public readonly record struct CableRouteResult(CableRouteOutcome Outcome, EndpointProblem Problem = EndpointProblem.None);
