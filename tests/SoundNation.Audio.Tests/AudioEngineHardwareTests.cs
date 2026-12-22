using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Plays a quiet tone through the real engine and records it back. CI excludes these with
/// --filter "Category!=Hardware"; on a desktop they are skipped unless
/// SOUNDNATION_TEST_RENDER_DEVICE names a playback device that nobody listens to, for example a
/// virtual device such as "Steam Streaming Speakers". The tone is -30 dBFS.
/// </summary>
[Trait("Category", "Hardware")]
public sealed class AudioEngineHardwareTests
{
    private const string DeviceVariable = "SOUNDNATION_TEST_RENDER_DEVICE";

    [Fact]
    public async Task AToneOnTheMeOutputArrivesWholeAndTheAudioThreadsStayClean()
    {
        var device = FindTestDevice();
        var cancellation = TestContext.Current.CancellationToken;
        var analyzer = new ToneAnalyzer([1000]);

        await using var engine = new AudioEngine();
        await engine.StartAsync(
            new AudioEngineConfiguration
            {
                Me = EndpointSelection.Device(device.Id),
                Others = EndpointSelection.Device(device.Id),
                BufferDuration = TimeSpan.FromMilliseconds(30),
            },
            cancellation);

        using (var loopback = StartLoopback(device.Id, analyzer))
        {
            var voice = engine.PlaySound(
                ToneGenerator.CreateLoopingTone(1000, -30, TimeSpan.FromSeconds(1)),
                new PlayOptions { OthersSend = 0f, Loop = true }).Voice;
            await Task.Delay(TimeSpan.FromSeconds(3), cancellation);

            var statistics = engine.GetStatistics();
            loopback.StopRecording();
            engine.StopSound(voice);

            TestContext.Current.TestOutputHelper?.WriteLine(
                $"me: {statistics.Me}{Environment.NewLine}others: {statistics.Others}{Environment.NewLine}" +
                $"tone {analyzer.ToneLevelDbfs(0):F2} dBFS, glitches {analyzer.Glitches}, max error {analyzer.MaxErrorRatio:F4}");
            Assert.True(statistics.Me.IsPlaying, statistics.Me.Endpoint.Status.ToString());
            Assert.True(statistics.Me.Callbacks > 100);
            Assert.Equal(0, statistics.Me.Underruns);
            Assert.Equal(0, statistics.Others.Underruns);
            Assert.Equal(0, statistics.Me.AudioThreadAllocatedBytes);
            Assert.Equal(0, statistics.Others.AudioThreadAllocatedBytes);
            Assert.InRange(statistics.Me.BufferMilliseconds, 25, 60);
            Assert.InRange(statistics.Me.LatencyMilliseconds, 5, 200);
        }

        Assert.True(analyzer.LevelBlocks > 10, "The tone did not arrive at the device.");
        Assert.InRange(analyzer.ToneLevelDbfs(0), -31, -29);
        Assert.Equal(0, analyzer.Glitches);

        await engine.StopAsync(cancellation);
        Assert.False(engine.IsRunning);
    }

    private static AudioDeviceInfo FindTestDevice()
    {
        var name = Environment.GetEnvironmentVariable(DeviceVariable);
        if (string.IsNullOrWhiteSpace(name))
        {
            Assert.Skip($"Set {DeviceVariable} to a silent playback device to run this test.");
        }

        using var catalog = new AudioDeviceCatalog();
        var matches = catalog.Enumerate()
            .Where(device => device.Direction == AudioDeviceDirection.Render
                && (device.Id == name || device.Name.Contains(name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Assert.True(matches.Count == 1, $"{DeviceVariable}='{name}' must match exactly one playback device; it matches {matches.Count}.");
        return matches[0];
    }

    private static WasapiRecorder StartLoopback(string renderDeviceId, ToneAnalyzer analyzer)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDevice(renderDeviceId);
        var recorder = new WasapiRecorderBuilder()
            .WithDevice(device)
            .WithLoopbackCapture()
            .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(AudioEngineFormat.SampleRate, AudioEngineFormat.ChannelCount))
            .Build();
        recorder.DataAvailable += (buffer, _, _, _) => analyzer.Process(MemoryMarshal.Cast<byte, float>(buffer));
        recorder.StartRecording();
        return recorder;
    }
}
