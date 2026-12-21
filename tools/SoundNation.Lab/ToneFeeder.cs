using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// Plays a steady quiet tone into the playback side of a virtual microphone (such as "Speakers (Steam
/// Streaming Microphone)"), so that the matching capture side can stand in for a real microphone.
/// </summary>
internal sealed class ToneFeeder : IWaveProvider, IDisposable
{
    private readonly WasapiPlayer _player;
    private readonly double _frequency;
    private readonly float _amplitude;
    private double _phase;
    private int _disposed;

    private ToneFeeder(MMDevice device, double frequencyHz, double peakDbfs)
    {
        _frequency = frequencyHz;
        _amplitude = ToneGenerator.DbfsToLinear(peakDbfs);
        Description = $"{frequencyHz} Hz at {peakDbfs} dBFS into '{device.FriendlyName}'";

        // WithDevice is essential: without it NAudio plays to the default device.
        _player = new WasapiPlayerBuilder()
            .WithDevice(device)
            .WithSharedMode()
            .WithEventSync()
            .WithLatency(50)
            .WithMmcssThreadPriority("Pro Audio")
            .Build();
    }

    public string Description { get; }

    public WaveFormat WaveFormat { get; } =
        WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount);

    public static ToneFeeder Start(MMDevice device, double frequencyHz, double peakDbfs)
    {
        var feeder = new ToneFeeder(device, frequencyHz, peakDbfs);
        try
        {
            feeder._player.Init(feeder);
            feeder._player.Play();
            return feeder;
        }
        catch
        {
            feeder.Dispose();
            throw;
        }
    }

    public int Read(Span<byte> buffer)
    {
        var samples = MemoryMarshal.Cast<byte, float>(buffer);
        ToneGenerator.FillSine(samples, _frequency, _amplitude, ref _phase);
        return samples.Length * sizeof(float);
    }

    /// <summary>Stops the tone. Safe to call more than once, from any thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _player.Dispose();
        }
    }
}
