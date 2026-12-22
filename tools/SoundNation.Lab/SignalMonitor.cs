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
    private float[]? _kept;
    private int _keptSamples;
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

    /// <summary>Records what Windows sends to a playback device, from every program.</summary>
    public static SignalMonitor StartLoopback(MMDevice renderDevice) =>
        Start(Configure(new WasapiRecorderBuilder().WithDevice(renderDevice).WithLoopbackCapture()).Build(), $"loopback of '{renderDevice.FriendlyName}'");

    /// <summary>Records from a capture device.</summary>
    public static SignalMonitor StartCapture(MMDevice captureDevice) =>
        Start(Configure(new WasapiRecorderBuilder().WithDevice(captureDevice)).Build(), $"recording from '{captureDevice.FriendlyName}'");

    /// <summary>
    /// Records only what this process plays, on all its devices together, and nothing other programs
    /// play (Windows' process loopback).
    /// </summary>
    public static async Task<SignalMonitor> StartOwnLoopbackAsync()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            throw new InvalidOperationException("Recording the Lab's own sound needs Windows 10 version 2004 or later.");
        }

        var recorder = await Configure(new WasapiRecorderBuilder()
            .WithProcessLoopback((uint)Environment.ProcessId, ProcessLoopbackMode.IncludeTargetProcessTree))
            .BuildAsync()
            .ConfigureAwait(false);
        return Start(recorder, "process loopback of the Lab's own sound");
    }

    /// <summary>Starts (or with <see langword="null"/>, stops) feeding the recording to an analyzer.</summary>
    public void Analyze(ToneAnalyzer? analyzer) => Volatile.Write(ref _analyzer, analyzer);

    /// <summary>Starts keeping what is recorded, up to a length.</summary>
    public void StartKeeping(TimeSpan duration)
    {
        Volatile.Write(ref _keptSamples, 0);
        Volatile.Write(ref _kept, new float[AudioEngineFormat.ToFrames(duration) * AudioEngineFormat.ChannelCount]);
    }

    /// <summary>Stops keeping, and gets what was kept since <see cref="StartKeeping"/>.</summary>
    public ReadOnlySpan<float> TakeKept()
    {
        var kept = Interlocked.Exchange(ref _kept, null);
        return kept.AsSpan(0, Volatile.Read(ref _keptSamples));
    }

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

    // The recording runs at the same priority as the engine, so that a gap it finds is not its own.
    private static WasapiRecorderBuilder Configure(WasapiRecorderBuilder builder) => builder
        .WithSharedMode()
        .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount))
        .WithBufferLength(100)
        .WithMmcssThreadPriority("Pro Audio");

    private static SignalMonitor Start(WasapiRecorder recorder, string description)
    {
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
        if (Volatile.Read(ref _kept) is { } kept)
        {
            var length = Math.Min(samples.Length, kept.Length - _keptSamples);
            samples[..length].CopyTo(kept.AsSpan(_keptSamples));
            Volatile.Write(ref _keptSamples, _keptSamples + length);
        }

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
