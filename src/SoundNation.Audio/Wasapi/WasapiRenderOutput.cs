using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio.Mixing;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// One output device: a WASAPI shared-mode, event-driven stream on its own device clock and its own
/// audio thread (NAudio's <see cref="WasapiPlayer"/>), filled by an <see cref="OutputMixer"/>.
/// </summary>
/// <remarks>
/// NAudio calls <see cref="Read"/> on its audio thread once per device period with the free part of
/// the device buffer. Everything that runs there follows the real-time rules in the README.
/// </remarks>
internal sealed class WasapiRenderOutput : IWaveProvider, IDisposable
{
    private const int BytesPerFrame = AudioEngineFormat.ChannelCount * sizeof(float);

    private readonly MMDevice _device;
    private readonly OutputMixer _mixer;
    private readonly int _bufferMilliseconds;
    private WasapiPlayer? _player;
    private long _framesWritten;
    private bool _clockFailed;

    public WasapiRenderOutput(MMDevice device, OutputMixer mixer, TimeSpan bufferDuration)
    {
        _device = device;
        _mixer = mixer;
        _bufferMilliseconds = (int)Math.Round(bufferDuration.TotalMilliseconds);
    }

    public WaveFormat WaveFormat { get; } =
        WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount);

    public RenderMonitor Monitor { get; } = new();

    public OutputMixer Mixer => _mixer;

    /// <summary>Opens the device stream and starts its audio thread.</summary>
    public void Start()
    {
        Monitor.SetPeriod(ReadDevicePeriod(_device));

        // WithDevice is essential: without it NAudio falls back to the default device.
        var player = new WasapiPlayerBuilder()
            .WithDevice(_device)
            .WithSharedMode()
            .WithEventSync()
            .WithLatency(_bufferMilliseconds)
            .WithMmcssThreadPriority("Pro Audio")
            .Build();
        try
        {
            player.PlaybackStopped += OnPlaybackStopped;
            player.Init(this);
            _player = player;
            Monitor.SetPlaying(true);
            player.Play();
        }
        catch
        {
            Monitor.SetPlaying(false);
            _player = null;
            player.Dispose();
            throw;
        }
    }

    /// <summary>Called by NAudio on the audio thread to fill the device buffer.</summary>
    public int Read(Span<byte> buffer)
    {
        var timestamp = Stopwatch.GetTimestamp();
        var frames = buffer.Length / BytesPerFrame;
        Monitor.OnCallback(frames, timestamp, GC.GetAllocatedBytesForCurrentThread());

        _mixer.Render(MemoryMarshal.Cast<byte, float>(buffer[..(frames * BytesPerFrame)]));
        _framesWritten += frames;

        // The clock is read from the third callback on, after the stream has started, so that
        // NAudio's one-time creation of the clock client falls inside the warm-up callbacks whose
        // allocations are not counted. Only steady-state values are recorded.
        if (Monitor.Callbacks > 2 && !_clockFailed)
        {
            MeasureLatency(record: Monitor.IsWarmedUp);
        }

        return frames * BytesPerFrame;
    }

    public void Dispose()
    {
        // Joins the audio thread.
        _player?.Dispose();
        _player = null;
        Monitor.SetPlaying(false);
    }

    // The device clock says how much has reached the endpoint; everything written beyond that is
    // still waiting, in the device buffer or inside the Windows audio engine.
    private void MeasureLatency(bool record)
    {
        try
        {
            var playedFrames = _player!.GetPosition() / BytesPerFrame;
            if (record)
            {
                Monitor.OnLatency((_framesWritten - playedFrames) * 1000.0 / AudioEngineFormat.SampleRate);
            }
        }
        catch (COMException)
        {
            // The clock is not available (the device is going away). Stop measuring; the stream
            // itself reports the failure.
            _clockFailed = true;
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        Monitor.SetPlaying(false);

        // Nothing reads this output's microphone queue any more. Without this the queue would fill
        // within half a second and every microphone packet after that would count as an overrun.
        _mixer.Microphone?.Close();
        if (e.Exception is not null)
        {
            // TODO(M1): reopen the device when it comes back (device invalidated, unplugged headset).
            Monitor.SetError(e.Exception.Message);
        }
    }

    private static TimeSpan ReadDevicePeriod(MMDevice device)
    {
        // Reading the period activates an audio client but opens no stream.
        using var client = device.CreateAudioClient();
        return TimeSpan.FromTicks(client.DefaultDevicePeriod);
    }
}
