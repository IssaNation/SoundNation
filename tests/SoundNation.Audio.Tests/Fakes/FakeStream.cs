using NAudio.CoreAudioApi;
using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// An opened fake device. The test plays the part of its audio thread.
/// </summary>
internal abstract class FakeStream(FakeEndpoint endpoint, TimeSpan buffer) : IDisposable
{
    private bool _stopped;

    public string EndpointId => endpoint.Id;

    public TimeSpan Buffer => buffer;

    public bool IsStarted { get; protected set; }

    public bool IsDisposed { get; private set; }

    /// <summary>Gets a value indicating whether the device's audio thread runs.</summary>
    public bool IsRunning => IsStarted && !IsDisposed && !_stopped;

    public void Dispose()
    {
        endpoint.CloseGate.Pass();
        IsDisposed = true;
    }

    /// <summary>Ends the stream as Windows does when the device goes away.</summary>
    public void Lose(int error = EndpointErrors.DeviceInvalidated) => Stop(new FakeAudioException(error));

    public void Stop(Exception? exception)
    {
        _stopped = true;
        OnStopped(exception);
    }

    protected abstract void OnStopped(Exception? exception);
}

/// <summary>An opened playback device.</summary>
internal sealed class FakeRenderDevice(FakeEndpoint endpoint, TimeSpan buffer) : FakeStream(endpoint, buffer), IRenderDevice
{
    private IRenderCallback? _callback;
    private long _played;

    public TimeSpan Period => TimeSpan.FromMilliseconds(10);

    public int Drains { get; private set; }

    public void Start(IRenderCallback callback)
    {
        _callback = callback;
        IsStarted = true;

        // A real device first asks for its whole buffer.
        _callback.Render(new float[AudioEngineFormat.ToFrames(Buffer) * AudioEngineFormat.ChannelCount]);
    }

    public long GetPlayedFrames() => _played;

    public void Drain() => Drains++;

    /// <summary>Asks for the next frames, as the device's audio thread does.</summary>
    /// <returns>What the engine rendered.</returns>
    public float[] Pump(int frames = 480)
    {
        var block = new float[frames * AudioEngineFormat.ChannelCount];
        Pump(block);
        return block;
    }

    public void Pump(Span<float> block)
    {
        _callback!.Render(block);
        _played += block.Length / AudioEngineFormat.ChannelCount;
    }

    protected override void OnStopped(Exception? exception) => _callback!.OnStopped(exception);
}

/// <summary>An opened recording device.</summary>
internal sealed class FakeCaptureDevice(FakeEndpoint endpoint, TimeSpan buffer) : FakeStream(endpoint, buffer), ICaptureDevice
{
    private ICaptureCallback? _callback;
    private long _position;

    public void Start(ICaptureCallback callback)
    {
        _callback = callback;
        IsStarted = true;
    }

    /// <summary>Delivers a packet, as the device's audio thread does.</summary>
    public void Push(ReadOnlySpan<float> interleaved, long captureTime, AudioClientBufferFlags flags = AudioClientBufferFlags.None)
    {
        _callback!.OnPacket(interleaved, flags, _position, captureTime);
        _position += interleaved.Length / AudioEngineFormat.ChannelCount;
    }

    protected override void OnStopped(Exception? exception) => _callback!.OnStopped(exception);
}
