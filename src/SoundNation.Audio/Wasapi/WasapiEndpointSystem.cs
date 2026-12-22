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
    private Connection? _connection;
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
        Connection? connection;
        lock (_gate)
        {
            _disposed = true;
            connection = _connection;
            _connection = null;
        }

        connection?.GiveUp();
    }

    private T WithEnumerator<T>(Func<MMDeviceEnumerator, T> use)
    {
        Connection connection;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            connection = _connection ??= new Connection(deviceId => DeviceChanged?.Invoke(deviceId));

            // Under the same lock, so that it cannot be given up in between.
            connection.Use.Enter();
        }

        try
        {
            return use(connection.Enumerator);
        }
        catch (Exception exception) when (EndpointErrors.IsServiceUnavailable(exception))
        {
            // The audio service stopped, and with it this enumerator and its notifications. The next
            // call, after the controller's backoff, starts afresh.
            GiveUp(connection);
            throw;
        }
        finally
        {
            connection.Use.Leave();
        }
    }

    private void GiveUp(Connection connection)
    {
        lock (_gate)
        {
            if (_connection != connection)
            {
                return;
            }

            _connection = null;
        }

        // Outside the lock: signing off waits for a notification that is being delivered.
        connection.GiveUp();
    }

    /// <summary>
    /// An enumerator and its notifications. The three controllers share it, and one of them can be inside a
    /// call, or stuck in one, when another gives it up.
    /// </summary>
    private sealed class Connection
    {
        private readonly MMDeviceNotificationClient _notifications;

        public Connection(Action<string> onDeviceChanged)
        {
            Enumerator = new MMDeviceEnumerator();
            Use = new SharedUse(Enumerator.Dispose);
            try
            {
                // Raised directly on Windows' own thread, which must not be held up: the handlers only make
                // a note.
                _notifications = Enumerator.CreateNotificationClient(useSynchronizationContext: false);
            }
            catch
            {
                Use.GiveUp();
                throw;
            }

            _notifications.DeviceAdded += (_, e) => onDeviceChanged(e.DeviceId);
            _notifications.DeviceRemoved += (_, e) => onDeviceChanged(e.DeviceId);
            _notifications.DeviceStateChanged += (_, e) => onDeviceChanged(e.DeviceId);
            _notifications.PropertyValueChanged += (_, e) =>
            {
                if (EndpointReader.IsDescribedBy(e.PropertyKey))
                {
                    onDeviceChanged(e.DeviceId);
                }
            };
        }

        public MMDeviceEnumerator Enumerator { get; }

        /// <summary>Gets the calls on <see cref="Enumerator"/>.</summary>
        public SharedUse Use { get; }

        /// <summary>Ends the notifications now, and releases the enumerator once no call is inside it.</summary>
        public void GiveUp()
        {
            try
            {
                // The notifications first. Windows keeps calling a client that never signed off, also after
                // the enumerator is released, and that ends the process with an access violation.
                _notifications.Dispose();
            }
            finally
            {
                Use.GiveUp();
            }
        }
    }
}
