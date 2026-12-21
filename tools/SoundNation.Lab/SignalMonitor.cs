using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// Records what actually reached a device, to check the engine's output from outside: the loopback
/// of a playback device (what Windows sent to it) or a capture device such as the far end of a
/// virtual cable. It feeds a <see cref="ToneAnalyzer"/> and can time when a sound first appears.
/// </summary>
internal sealed class SignalMonitor : IDisposable
{
    // A sample above this (-50 dBFS) is the start of a sound; the engine's silence is exactly zero.
    private const float OnsetThreshold = 0.00316f;

    private const long HundredNanosecondsPerSecond = 10_000_000;

    private readonly WasapiRecorder _recorder;
    private ToneAnalyzer? _analyzer;
    private long _armedAt;
    private long _onsetAt;
    private long _packets;
    private long _discontinuities;

    private SignalMonitor(WasapiRecorder recorder, string description)
    {
        _recorder = recorder;
        Description = description;
        _recorder.DataAvailable += OnDataAvailable;
    }

    public string Description { get; }

    public long Packets => Volatile.Read(ref _packets);

    /// <summary>Gets the packets Windows flagged as following a gap in the recording itself.</summary>
    public long Discontinuities => Volatile.Read(ref _discontinuities);

    /// <summary>Records what Windows sends to a playback device.</summary>
    public static SignalMonitor StartLoopback(MMDevice renderDevice) =>
        Start(new WasapiRecorderBuilder().WithDevice(renderDevice).WithLoopbackCapture(), $"loopback of '{renderDevice.FriendlyName}'");

    /// <summary>Records from a capture device.</summary>
    public static SignalMonitor StartCapture(MMDevice captureDevice) =>
        Start(new WasapiRecorderBuilder().WithDevice(captureDevice), $"recording from '{captureDevice.FriendlyName}'");

    /// <summary>Starts (or with <see langword="null"/>, stops) feeding the recording to an analyzer.</summary>
    public void Analyze(ToneAnalyzer? analyzer) => Volatile.Write(ref _analyzer, analyzer);

    /// <summary>Starts waiting for the next sound; <see cref="TryGetOnset"/> reports when it arrived.</summary>
    /// <param name="timestamp">The <see cref="Stopwatch"/> time the sound was started.</param>
    public void ArmOnset(long timestamp)
    {
        Volatile.Write(ref _onsetAt, 0);
        Volatile.Write(ref _armedAt, ToHundredNanoseconds(timestamp));
    }

    /// <summary>Gets the time from <see cref="ArmOnset"/> to the sound's first sample at the device.</summary>
    public bool TryGetOnset(out TimeSpan delay)
    {
        var onset = Volatile.Read(ref _onsetAt);
        var armed = Volatile.Read(ref _armedAt);
        delay = TimeSpan.FromTicks(onset - armed);
        return onset != 0 && armed != 0;
    }

    public void Stop() => _recorder.StopRecording();

    public void Dispose()
    {
        _recorder.DataAvailable -= OnDataAvailable;
        _recorder.Dispose();
    }

    private static SignalMonitor Start(WasapiRecorderBuilder builder, string description)
    {
        // The recording runs at the same priority as the engine, so that a gap it finds is not its own.
        var recorder = builder
            .WithSharedMode()
            .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount))
            .WithBufferLength(100)
            .WithMmcssThreadPriority("Pro Audio")
            .Build();
        var monitor = new SignalMonitor(recorder, description);
        try
        {
            recorder.StartRecording();
            return monitor;
        }
        catch
        {
            monitor.Dispose();
            throw;
        }
    }

    // TimeSpan ticks are 100 ns, the unit WASAPI reports capture times in.
    private static long ToHundredNanoseconds(long stopwatchTimestamp) =>
        (long)((Int128)stopwatchTimestamp * HundredNanosecondsPerSecond / Stopwatch.Frequency);

    private void OnDataAvailable(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        var samples = MemoryMarshal.Cast<byte, float>(buffer);
        Volatile.Read(ref _analyzer)?.Process(samples);

        if ((flags & AudioClientBufferFlags.DataDiscontinuity) != 0 && _packets > 0)
        {
            Volatile.Write(ref _discontinuities, _discontinuities + 1);
        }

        var armed = Volatile.Read(ref _armedAt);
        if (armed != 0 && Volatile.Read(ref _onsetAt) == 0)
        {
            for (var i = 0; i < samples.Length; i++)
            {
                if (Math.Abs(samples[i]) > OnsetThreshold)
                {
                    var frame = i / AudioEngineFormat.ChannelCount;
                    var onset = qpcPosition + (frame * HundredNanosecondsPerSecond / AudioEngineFormat.SampleRate);
                    if (onset > armed)
                    {
                        Volatile.Write(ref _onsetAt, onset);
                    }

                    break;
                }
            }
        }

        Volatile.Write(ref _packets, _packets + 1);
    }
}
