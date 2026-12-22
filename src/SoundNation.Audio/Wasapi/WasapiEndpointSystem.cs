using NAudio.CoreAudioApi;
using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// The real <see cref="IEndpointSystem"/>: Windows Core Audio through NAudio. It opens exactly the devices
/// asked for by ID, and never writes a Windows setting.
/// </summary>
internal sealed class WasapiEndpointSystem : IEndpointSystem
{
    private readonly Lock _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    private bool _disposed;

    /// <inheritdoc/>
    public event Action<string>? DeviceChanged;

    /// <inheritdoc/>
    public EndpointDescription? Describe(string deviceId) => WithEnumerator(enumerator =>
    {
        try
        {
            using var device = enumerator.GetDevice(deviceId);
            return EndpointReader.Describe(device);
        }
        catch (Exception exception) when (exception.HResult is EndpointErrors.NotFound or EndpointErrors.InvalidArgument)
        {
            // Windows has forgotten the device, or the stored ID was never a valid one.
            return null;
        }
    });

    /// <inheritdoc/>
    public IRenderDevice OpenRender(string deviceId, TimeSpan buffer) =>
        WithEnumerator(enumerator => new WasapiRenderDevice(enumerator.GetDevice(deviceId), buffer));

    /// <inheritdoc/>
    public ICaptureDevice OpenCapture(string deviceId, TimeSpan buffer) =>
        WithEnumerator(enumerator => new WasapiCaptureDevice(enumerator.GetDevice(deviceId), buffer));

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Release();
        }
    }

    private T WithEnumerator<T>(Func<MMDeviceEnumerator, T> use)
    {
        MMDeviceEnumerator enumerator;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            enumerator = _enumerator ??= CreateEnumerator();
        }

        try
        {
            return use(enumerator);
        }
        catch (Exception exception) when (EndpointErrors.IsServiceUnavailable(exception))
        {
            // The audio service stopped, and with it this enumerator and its notifications. The next
            // call, after the controller's backoff, starts afresh.
            lock (_gate)
            {
                if (_enumerator == enumerator)
                {
                    Release();
                }
            }

            throw;
        }
    }

    private MMDeviceEnumerator CreateEnumerator()
    {
        var enumerator = new MMDeviceEnumerator();
        try
        {
            // Raised directly on Windows' own thread, which must not be held up: the handlers only make
            // a note.
            var notifications = enumerator.CreateNotificationClient(useSynchronizationContext: false);
            notifications.DeviceAdded += (_, e) => DeviceChanged?.Invoke(e.DeviceId);
            notifications.DeviceRemoved += (_, e) => DeviceChanged?.Invoke(e.DeviceId);
            notifications.DeviceStateChanged += (_, e) => DeviceChanged?.Invoke(e.DeviceId);
            notifications.PropertyValueChanged += (_, e) =>
            {
                if (EndpointReader.IsDescribedBy(e.PropertyKey))
                {
                    DeviceChanged?.Invoke(e.DeviceId);
                }
            };
            _notifications = notifications;
            return enumerator;
        }
        catch
        {
            enumerator.Dispose();
            throw;
        }
    }

    private void Release()
    {
        // The notifications first. Windows keeps calling a client that never signed off, also after the
        // enumerator is released, and that ends the process with an access violation.
        _notifications?.Dispose();
        _notifications = null;
        _enumerator?.Dispose();
        _enumerator = null;
    }
}
