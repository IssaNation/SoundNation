using SoundNation.Audio;
using SoundNation.Core.Localization;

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
        EndpointAction.Retry => Texts.Common_TryAgain,
        EndpointAction.ChooseDevice => Texts.Device_ChooseAnother,
        EndpointAction.OpenPrivacySettings => Texts.Device_OpenPrivacy,
        _ => null,
    };

    /// <summary>
    /// Describes a device's status.
    /// </summary>
    /// <param name="status">The status.</param>
    public static EndpointAdvice For(in EndpointStatus status)
    {
        var name = status.DeviceName ?? Texts.Device_Unnamed;
        var isMicrophone = status.Role == EndpointRole.Microphone;

        // Without the cable others hear nothing at all, while a headset that is off is everyday life.
        var missing = status.Role == EndpointRole.Others ? Severity.Warning : Severity.Information;
        return status.Problem switch
        {
            EndpointProblem.None when status.State == EndpointState.Running => new(
                status.Role switch
                {
                    EndpointRole.Me => Texts.Device_RunningMe.With(name),
                    EndpointRole.Others => Texts.Device_RunningOthers.With(name),
                    _ => Texts.Device_RunningMicrophone.With(name),
                },
                Severity.None),
            EndpointProblem.None when status.State == EndpointState.Opening => new(Texts.Device_Opening.With(name), Severity.None),
            EndpointProblem.None => new(isMicrophone ? Texts.Device_MicrophoneOff : Texts.Device_NotInUse, Severity.None),
            EndpointProblem.NotSelected => new(
                status.Role switch
                {
                    EndpointRole.Me => Texts.Device_NoneMe,
                    EndpointRole.Others => Texts.Device_NoneOthers,
                    _ => Texts.Device_NoneMicrophone,
                },
                Severity.Information,
                EndpointAction.ChooseDevice),
            EndpointProblem.VoiceSourceNone => new(Texts.Device_MicrophoneOff, Severity.None),
            EndpointProblem.NotFound or EndpointProblem.NotPresent or EndpointProblem.Lost => new(
                Texts.Device_NotConnected.With(name),
                missing,
                EndpointAction.ChooseDevice),
            EndpointProblem.InUseExclusive => new(
                Texts.Device_InUse.With(name),
                Severity.Warning,
                EndpointAction.Retry),
            EndpointProblem.AccessDenied when isMicrophone => new(
                Texts.Device_MicrophoneDenied,
                Severity.Warning,
                EndpointAction.OpenPrivacySettings),
            EndpointProblem.AccessDenied => new(Texts.Device_Denied.With(name), Severity.Warning, EndpointAction.Retry),
            EndpointProblem.AudioServiceUnavailable => new(
                Texts.Device_NoAudioService, Severity.Warning, EndpointAction.Retry),
            EndpointProblem.Unresponsive => new(
                Texts.Device_Unresponsive.With(name), Severity.Warning, EndpointAction.Retry),
            EndpointProblem.FeedbackLoop => new(
                Texts.Device_FeedbackLoop.With(name),
                Severity.Warning,
                EndpointAction.ChooseDevice),
            EndpointProblem.FeedbackUnchecked => new(
                Texts.Device_FeedbackUnchecked.With(name),
                Severity.Warning,
                EndpointAction.Retry),
            EndpointProblem.SameAsOthers => new(
                Texts.Device_SameAsOthers.With(name),
                Severity.Warning,
                EndpointAction.ChooseDevice),
            EndpointProblem.WrongDirection => new(
                isMicrophone ? Texts.Device_CannotRecord.With(name) : Texts.Device_CannotPlay.With(name),
                Severity.Warning,
                EndpointAction.ChooseDevice),
            _ => new(
                status.HResult == 0 ? Texts.Device_OpenFailed.With(name) : Texts.Device_OpenFailedWithCode.With(name, status.HResult),
                Severity.Warning,
                EndpointAction.Retry),
        };
    }
}
