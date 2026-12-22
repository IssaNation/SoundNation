namespace SoundNation.Audio;

/// <summary>
/// What one of the engine's devices is doing. <see cref="EndpointStatus.Problem"/> says why.
/// </summary>
public enum EndpointState
{
    /// <summary>Closed on purpose: the engine is stopped, or no device is needed.</summary>
    Off,

    /// <summary>Being opened.</summary>
    Opening,

    /// <summary>Open, with audio flowing. See <see cref="EndpointStatus.Problem"/> for a microphone that others cannot hear yet.</summary>
    Running,

    /// <summary>The device is not there. It opens by itself when it comes back.</summary>
    Waiting,

    /// <summary>
    /// The device is there but does not open. The engine tries again after 0.5, 1, 2, 5, 10 and then
    /// every 30 seconds, and whenever Windows reports a change to the device.
    /// </summary>
    Failed,

    /// <summary>The engine refuses to open the device until the selection changes.</summary>
    Blocked,
}
