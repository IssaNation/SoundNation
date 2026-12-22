namespace SoundNation.Audio.Endpoints;

/// <summary>
/// The engine's view of Windows audio devices, separated so that everything above it is tested without
/// hardware. The calls block, and with a bad driver they may never return.
/// </summary>
internal interface IEndpointSystem : IDisposable
{
    /// <summary>Raised with a device's ID when it is added, removed, enabled, disabled, renamed or changes its format. Handlers must return at once.</summary>
    event Action<string>? DeviceChanged;

    /// <summary>Reads what Windows knows about a device, or <see langword="null"/> when it does not know the ID.</summary>
    EndpointDescription? Describe(string deviceId);

    /// <summary>Opens a playback device. Nothing plays before <see cref="IRenderDevice.Start"/>.</summary>
    IRenderDevice OpenRender(string deviceId, TimeSpan buffer);

    /// <summary>Opens a recording device. Nothing is recorded before <see cref="ICaptureDevice.Start"/>.</summary>
    ICaptureDevice OpenCapture(string deviceId, TimeSpan buffer);
}
