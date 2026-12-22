using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// A playback device opened as a WASAPI shared-mode, event-driven stream with its own audio thread
/// (NAudio's <see cref="WasapiPlayer"/>).
/// </summary>
/// <remarks>
/// NAudio calls <see cref="Read"/> on its audio thread once per device period with the free part of
/// the device buffer. Everything that runs there follows the real-time rules in the README.
/// </remarks>
internal sealed class WasapiRenderDevice : IRenderDevice, IWaveProvider
{
    private const int BytesPerFrame = AudioEngineFormat.ChannelCount * sizeof(float);

    private readonly MMDevice _device;
    private readonly WasapiPlayer _player;
    private readonly TimeSpan _buffer;
    private IRenderCallback? _callback;

    /// <summary>Opens the stream. It takes over <paramref name="device"/>, also when it fails.</summary>
    public WasapiRenderDevice(MMDevice device, TimeSpan buffer)
    {
        _device = device;
        _buffer = buffer;
        WasapiPlayer? player = null;
        try
        {
            Period = ReadPeriod(device);

            // WithDevice is essential: without it NAudio falls back to the default device.
            player = new WasapiPlayerBuilder()
                .WithDevice(device)
                .WithSharedMode()
                .WithEventSync()
                .WithLatency((int)Math.Round(buffer.TotalMilliseconds))
                .WithMmcssThreadPriority("Pro Audio")
                .Build();
            player.PlaybackStopped += (_, e) => _callback?.OnStopped(e.Exception);
            player.Init(this);
            _player = player;
        }
        catch
        {
            player?.Dispose();
            device.Dispose();
            throw;
        }
    }

    public WaveFormat WaveFormat { get; } =
        WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount);

    /// <inheritdoc/>
    public TimeSpan Period { get; }

    /// <inheritdoc/>
    public void Start(IRenderCallback callback)
    {
        _callback = callback;
        _player.Play();
    }

    /// <summary>Called by NAudio on the audio thread to fill the device buffer.</summary>
    public int Read(Span<byte> buffer)
    {
        var length = buffer.Length - (buffer.Length % BytesPerFrame);
        _callback!.Render(MemoryMarshal.Cast<byte, float>(buffer[..length]));
        return length;
    }

    /// <inheritdoc/>
    public long GetPlayedFrames()
    {
        try
        {
            return _player.GetPosition() / BytesPerFrame;
        }
        catch (COMException)
        {
            // The clock is not available (the device is going away). The stream itself reports the failure.
            return -1;
        }
    }

    /// <inheritdoc/>
    public void Drain() => Thread.Sleep(_buffer + (2 * Period));

    public void Dispose()
    {
        try
        {
            // Joins the audio thread, without a limit of its own.
            _player.Dispose();
        }
        finally
        {
            _device.Dispose();
        }
    }

    private static TimeSpan ReadPeriod(MMDevice device)
    {
        // Reading the period activates an audio client but opens no stream.
        using var client = device.CreateAudioClient();
        return TimeSpan.FromTicks(client.DefaultDevicePeriod);
    }
}
