using SoundNation.Audio;

namespace SoundNation.App.Services;

/// <summary>
/// How much something needs the user.
/// </summary>
internal enum Severity
{
    /// <summary>All is as it should be.</summary>
    None,

    /// <summary>Good to know, such as a headset that is switched off.</summary>
    Information,

    /// <summary>Something does not work until the user does something.</summary>
    Warning,
}

/// <summary>
/// What the user can do about a device.
/// </summary>
internal enum EndpointAction
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>Try the device again now.</summary>
    Retry,

    /// <summary>Choose another device.</summary>
    ChooseDevice,

    /// <summary>Open Windows' privacy settings for the microphone.</summary>
    OpenPrivacySettings,
}

/// <summary>
/// The state of one of the engine's devices in words.
/// </summary>
/// <param name="Text">One or two sentences.</param>
/// <param name="Severity">How much it needs the user.</param>
/// <param name="Action">What helps, if anything does.</param>
internal sealed record EndpointAdvice(string Text, Severity Severity, EndpointAction Action = EndpointAction.None)
{
    /// <summary>
    /// Gets the words for a button that does <see cref="Action"/>, or <see langword="null"/> for no button.
    /// </summary>
    public string? ActionText => Action switch
    {
        EndpointAction.Retry => "Try again",
        EndpointAction.ChooseDevice => "Choose another device",
        EndpointAction.OpenPrivacySettings => "Open privacy settings",
        _ => null,
    };

    /// <summary>
    /// Describes a device's status.
    /// </summary>
    /// <param name="status">The status.</param>
    public static EndpointAdvice For(in EndpointStatus status)
    {
        var name = status.DeviceName ?? "The device";
        var isMicrophone = status.Role == EndpointRole.Microphone;

        // Without the cable others hear nothing at all, while a headset that is off is everyday life.
        var missing = status.Role == EndpointRole.Others ? Severity.Warning : Severity.Information;
        return status.Problem switch
        {
            EndpointProblem.None when status.State == EndpointState.Running => new(
                status.Role switch
                {
                    EndpointRole.Me => $"You hear sounds on {name}.",
                    EndpointRole.Others => $"What others should hear goes to {name}.",
                    _ => $"{name} is on.",
                },
                Severity.None),
            EndpointProblem.None when status.State == EndpointState.Opening => new($"{name} is being opened.", Severity.None),
            EndpointProblem.None => new(isMicrophone ? "The microphone is off." : "This device is not in use.", Severity.None),
            EndpointProblem.NotSelected => new(
                status.Role switch
                {
                    EndpointRole.Me => "No device is chosen, so you do not hear your sounds.",
                    EndpointRole.Others => "No device is chosen, so others hear nothing from SoundNation.",
                    _ => "No microphone is chosen.",
                },
                Severity.Information,
                EndpointAction.ChooseDevice),
            EndpointProblem.VoiceSourceNone => new("The microphone is off.", Severity.None),
            EndpointProblem.NotFound or EndpointProblem.NotPresent or EndpointProblem.Lost => new(
                $"{name} is not connected. SoundNation uses it again as soon as it is back.",
                missing,
                EndpointAction.ChooseDevice),
            EndpointProblem.InUseExclusive => new(
                $"Another program uses {name} for itself alone. Close that program, or choose another device.",
                Severity.Warning,
                EndpointAction.Retry),
            EndpointProblem.AccessDenied when isMicrophone => new(
                "Windows does not let SoundNation use the microphone. Turn on microphone access for desktop apps.",
                Severity.Warning,
                EndpointAction.OpenPrivacySettings),
            EndpointProblem.AccessDenied => new($"Windows does not let SoundNation use {name}.", Severity.Warning, EndpointAction.Retry),
            EndpointProblem.AudioServiceUnavailable => new(
                "The Windows Audio service is not running, so nothing can be played or recorded.", Severity.Warning, EndpointAction.Retry),
            EndpointProblem.Unresponsive => new(
                $"{name} does not answer. Unplug it and plug it in again, or choose another device.", Severity.Warning, EndpointAction.Retry),
            EndpointProblem.FeedbackLoop => new(
                $"{name} records what others hear, so your sounds would go round in circles. Choose your real microphone.",
                Severity.Warning,
                EndpointAction.ChooseDevice),
            EndpointProblem.FeedbackUnchecked => new(
                $"Others do not hear your microphone yet: Windows has not said whether {name} belongs to the device others hear. SoundNation keeps asking.",
                Severity.Warning,
                EndpointAction.Retry),
            EndpointProblem.SameAsOthers => new(
                $"Others hear {name} too, so it cannot be the device only you hear. Choose your headphones.",
                Severity.Warning,
                EndpointAction.ChooseDevice),
            EndpointProblem.WrongDirection => new(
                isMicrophone ? $"{name} cannot record. Choose a microphone." : $"{name} cannot play sounds. Choose headphones or speakers.",
                Severity.Warning,
                EndpointAction.ChooseDevice),
            _ => new(
                status.HResult == 0 ? $"{name} could not be opened." : $"{name} could not be opened (error 0x{status.HResult:X8}).",
                Severity.Warning,
                EndpointAction.Retry),
        };
    }
}
