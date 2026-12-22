using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// A recording device opened as a WASAPI shared-mode stream on its own audio thread (NAudio's
/// <see cref="WasapiRecorder"/>), converted by Windows to the engine format.
/// </summary>
internal sealed class WasapiCaptureDevice : ICaptureDevice
{
    private readonly MMDevice _device;
    private readonly WasapiRecorder _recorder;
    private ICaptureCallback? _callback;

    /// <summary>Prepares the stream. It takes over <paramref name="device"/>, also when it fails.</summary>
    public WasapiCaptureDevice(MMDevice device, TimeSpan buffer)
    {
        _device = device;
        try
        {
            // WithDevice is essential: without it NAudio falls back to the default microphone.
            _recorder = new WasapiRecorderBuilder()
                .WithDevice(device)
                .WithSharedMode()
                .WithEventSync()
                .WithBufferLength((int)Math.Round(buffer.TotalMilliseconds))
                .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount))
                .WithMmcssThreadPriority("Pro Audio")
                .Build();
        }
        catch
        {
            device.Dispose();
            throw;
        }

        _recorder.DataAvailable += OnDataAvailable;
        _recorder.RecordingStopped += (_, e) => _callback?.OnStopped(e.Exception);
    }

    /// <inheritdoc/>
    public void Start(ICaptureCallback callback)
    {
        _callback = callback;
        _recorder.StartRecording();
    }

    public void Dispose()
    {
        try
        {
            // Joins the capture thread, without a limit of its own.
            _recorder.Dispose();
        }
        finally
        {
            _device.Dispose();
        }
    }

    // Runs on the capture thread for every packet: the real-time rules apply. The packet's performance
    // counter position is in 100 ns units, as IAudioCaptureClient::GetBuffer documents.
    private void OnDataAvailable(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition) =>
        _callback!.OnPacket(MemoryMarshal.Cast<byte, float>(buffer), flags, devicePosition, qpcPosition);
}
