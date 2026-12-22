namespace SoundNation.Audio.Endpoints;

/// <summary>
/// Turns Windows audio errors into <see cref="EndpointProblem"/>s.
/// </summary>
internal static class EndpointErrors
{
    public const int DeviceInvalidated = unchecked((int)0x88890004);
    public const int DeviceInUse = unchecked((int)0x8889000A);
    public const int ServiceNotRunning = unchecked((int)0x88890010);
    public const int NotFound = unchecked((int)0x80070490);
    public const int InvalidArgument = unchecked((int)0x80070057);
    public const int AccessDenied = unchecked((int)0x80070005);

    // The connection to the audio service broke, or the service was never there.
    private const int RpcServerUnavailable = unchecked((int)0x800706BA);
    private const int RpcCallFailed = unchecked((int)0x800706BE);
    private const int RpcDisconnected = unchecked((int)0x80010108);
    private const int ClassNotRegistered = unchecked((int)0x80040154);

    public static EndpointProblem Classify(Exception exception) => exception.HResult switch
    {
        DeviceInvalidated => EndpointProblem.NotPresent,
        NotFound => EndpointProblem.NotFound,
        DeviceInUse => EndpointProblem.InUseExclusive,
        AccessDenied => EndpointProblem.AccessDenied,
        ServiceNotRunning or RpcServerUnavailable or RpcCallFailed or RpcDisconnected or ClassNotRegistered => EndpointProblem.AudioServiceUnavailable,
        _ => EndpointProblem.OpenFailed,
    };

    public static bool IsServiceUnavailable(Exception exception) => Classify(exception) == EndpointProblem.AudioServiceUnavailable;
}
