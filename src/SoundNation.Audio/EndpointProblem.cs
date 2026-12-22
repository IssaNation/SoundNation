namespace SoundNation.Audio;

/// <summary>
/// Why one of the engine's devices is not running, or runs without others hearing it.
/// </summary>
public enum EndpointProblem
{
    /// <summary>No problem.</summary>
    None,

    /// <summary>No device is selected.</summary>
    NotSelected,

    /// <summary>The voice source does not need the microphone: it is off, or it is external and there is no voice changer.</summary>
    VoiceSourceNone,

    /// <summary>Windows does not know the device.</summary>
    NotFound,

    /// <summary>The device is known but not usable now: unplugged, turned off or disabled.</summary>
    NotPresent,

    /// <summary>The device went away, or Windows took the stream away, while it was running.</summary>
    Lost,

    /// <summary>Another program uses the device in exclusive mode.</summary>
    InUseExclusive,

    /// <summary>Windows denies access; for a microphone, usually its privacy settings.</summary>
    AccessDenied,

    /// <summary>The Windows audio service is not running.</summary>
    AudioServiceUnavailable,

    /// <summary>
    /// The device did not answer within five seconds. It is tried again only when Windows reports a
    /// change to it, or on <see cref="IAudioEngine.RetryEndpoint"/>.
    /// </summary>
    Unresponsive,

    /// <summary>
    /// The microphone belongs to the same device as the others output, such as the far end of the same
    /// virtual cable, and would feed what others hear back into itself.
    /// </summary>
    FeedbackLoop,

    /// <summary>
    /// The microphone runs, but others do not hear it, because Windows did not say whether it belongs to the
    /// same device as the others output (see <see cref="FeedbackLoop"/>). The state is
    /// <see cref="EndpointState.Running"/>. The engine asks again after 0.5, 1, 2, 5, 10 and then every 30
    /// seconds, when the others output opens, when Windows reports a change to either device, and on
    /// <see cref="IAudioEngine.RetryEndpoint"/>. If Windows did not answer within five seconds, it is not asked
    /// again on a schedule, but when that answer does come.
    /// </summary>
    FeedbackUnchecked,

    /// <summary>
    /// The device selected for me is the one others hear, so they would hear everything meant for you alone.
    /// It opens once me or others is set to another device.
    /// </summary>
    SameAsOthers,

    /// <summary>A recording device was selected for playback, or the other way round.</summary>
    WrongDirection,

    /// <summary>The device could not be opened for another reason; see <see cref="EndpointStatus.HResult"/>.</summary>
    OpenFailed,

    /// <summary>A fault in SoundNation itself stopped the stream.</summary>
    Internal,
}
