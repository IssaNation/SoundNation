using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// A table of audio devices that can be plugged, unplugged, made to fail and made to hang.
/// </summary>
internal sealed class FakeEndpointSystem : IEndpointSystem
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, FakeEndpoint> _endpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FakeStream> _streams = [];
    private int _openCalls;

    public event Action<string>? DeviceChanged;

    /// <summary>Gets or sets an error that every call fails with, as while the audio service is stopped.</summary>
    public Exception? ServiceError { get; set; }

    /// <summary>Gets the number of open calls so far, failed ones included.</summary>
    public int OpenCalls => Volatile.Read(ref _openCalls);

    public bool IsDisposed { get; private set; }

    /// <summary>Gets every stream opened so far, oldest first.</summary>
    public IReadOnlyList<FakeStream> Streams
    {
        get
        {
            lock (_gate)
            {
                return [.. _streams];
            }
        }
    }

    public FakeEndpoint Add(FakeEndpoint endpoint)
    {
        lock (_gate)
        {
            _endpoints[endpoint.Id] = endpoint;
        }

        return endpoint;
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            _endpoints.Remove(id);
        }
    }

    public void RaiseChanged(string id) => DeviceChanged?.Invoke(id);

    /// <summary>Gets the streams opened on one device, oldest first.</summary>
    public IReadOnlyList<FakeStream> StreamsOf(string id) => [.. Streams.Where(stream => stream.EndpointId == id)];

    public FakeRenderDevice Render(string id) => (FakeRenderDevice)StreamsOf(id)[^1];

    public FakeCaptureDevice Capture(string id) => (FakeCaptureDevice)StreamsOf(id)[^1];

    /// <inheritdoc/>
    public EndpointDescription? Describe(string deviceId)
    {
        if (ServiceError is { } error)
        {
            throw error;
        }

        FakeEndpoint? endpoint;
        lock (_gate)
        {
            endpoint = _endpoints.GetValueOrDefault(deviceId);
        }

        // A call that is held up still answers with what was true when it was made.
        var description = endpoint?.Describe();
        endpoint?.DescribeGate.Pass();
        return description;
    }

    /// <inheritdoc/>
    public IRenderDevice OpenRender(string deviceId, TimeSpan buffer) =>
        Open(deviceId, endpoint => new FakeRenderDevice(endpoint, buffer));

    /// <inheritdoc/>
    public ICaptureDevice OpenCapture(string deviceId, TimeSpan buffer) =>
        Open(deviceId, endpoint => new FakeCaptureDevice(endpoint, buffer));

    public void Dispose() => IsDisposed = true;

    private T Open<T>(string deviceId, Func<FakeEndpoint, T> create)
        where T : FakeStream
    {
        Interlocked.Increment(ref _openCalls);
        FakeEndpoint? endpoint;
        lock (_gate)
        {
            endpoint = _endpoints.GetValueOrDefault(deviceId);
        }

        if ((ServiceError ?? endpoint?.OpenError) is { } error)
        {
            throw error;
        }

        if (endpoint is not { IsActive: true })
        {
            throw new FakeAudioException(EndpointErrors.DeviceInvalidated);
        }

        endpoint.OpenGate.Pass();
        var stream = create(endpoint);
        lock (_gate)
        {
            _streams.Add(stream);
            var open = _streams.Count(other => other.EndpointId == deviceId && !other.IsDisposed);
            endpoint.MostOpenAtOnce = Math.Max(endpoint.MostOpenAtOnce, open);
        }

        return stream;
    }
}
