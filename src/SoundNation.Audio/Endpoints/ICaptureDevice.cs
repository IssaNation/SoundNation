namespace SoundNation.Audio.Endpoints;

/// <summary>
/// One opened recording device.
/// </summary>
internal interface ICaptureDevice : IDisposable
{
    /// <summary>Starts handing packets to <paramref name="callback"/> on the device's own thread.</summary>
    void Start(ICaptureCallback callback);
}
