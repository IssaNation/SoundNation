using System.Globalization;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>Formats engine statistics and signal checks for the console.</summary>
internal static class AudioReport
{
    public static string Ms(double milliseconds) =>
        double.IsNaN(milliseconds) ? "n/a" : milliseconds.ToString("F1", CultureInfo.InvariantCulture);

    public static string Db(double dbfs) =>
        double.IsNegativeInfinity(dbfs) ? "silent" : dbfs.ToString("F2", CultureInfo.InvariantCulture);

    public static string Ppm(double ppm) =>
        ppm.ToString("+0;-0;0", CultureInfo.InvariantCulture);

    public static string Time(TimeSpan elapsed) =>
        elapsed.ToString(elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture);

    public static void WriteOutput(TextWriter output, string name, OutputStatistics statistics)
    {
        output.WriteLine(
            $"{name,-11} {(statistics.IsPlaying ? "playing" : "STOPPED")}{(statistics.Error is { } error ? $" ({error})" : string.Empty)}; " +
            $"buffer {Ms(statistics.BufferMilliseconds)} ms, period {Ms(statistics.PeriodMilliseconds)} ms; " +
            $"write-to-endpoint latency {Ms(statistics.LatencyMilliseconds)} ms ({Ms(statistics.MinLatencyMilliseconds)} to {Ms(statistics.MaxLatencyMilliseconds)})");
        output.WriteLine(
            $"{string.Empty,-11} callbacks {statistics.Callbacks}, underruns {statistics.Underruns}, late {statistics.LateCallbacks} " +
            $"(longest gap {Ms(statistics.MaxCallbackIntervalMilliseconds)} ms), least headroom {Ms(statistics.MinHeadroomMilliseconds)} ms; " +
            $"voices {statistics.ActiveVoices}, rejected {statistics.VoicesRejected}, commands dropped {statistics.CommandsDropped}; " +
            $"audio thread priority {Priority(statistics.AudioThreadPriority)}, allocated {statistics.AudioThreadAllocatedBytes} B");
        var queue = statistics.MicrophoneQueue;
        if (queue.IsRunning || queue.TargetMilliseconds > 0)
        {
            output.WriteLine(
                $"{string.Empty,-11} microphone queue {(queue.IsRunning ? "running" : "priming")}: level {Ms(queue.LevelMilliseconds)} ms " +
                $"({Ms(queue.MinLevelMilliseconds)} to {Ms(queue.MaxLevelMilliseconds)}, target {Ms(queue.TargetMilliseconds)}), " +
                $"correction {Ppm(queue.CorrectionPpm)} ppm, underruns {queue.Underruns}, resyncs {queue.Resyncs}");
        }
    }

    public static void WriteMicrophone(TextWriter output, MicrophoneStatistics statistics)
    {
        output.WriteLine(
            $"{"microphone",-11} {(statistics.IsCapturing ? "capturing" : "STOPPED")}{(statistics.Error is { } error ? $" ({error})" : string.Empty)}; " +
            $"packets {statistics.Packets}, discontinuities {statistics.Discontinuities}, overruns {statistics.Overruns} " +
            $"({statistics.DroppedFrames} frames dropped), longest gap {Ms(statistics.MaxPacketIntervalMilliseconds)} ms; " +
            $"position jumps {statistics.PositionJumps} (a diagnostic, not counted as glitches); " +
            $"audio thread priority {Priority(statistics.AudioThreadPriority)}, allocated {statistics.AudioThreadAllocatedBytes} B");
    }

    public static void WriteSignal(TextWriter output, string name, SignalMonitor monitor, ToneAnalyzer analyzer)
    {
        var tones = string.Join(", ", analyzer.Frequencies.Select((frequency, index) =>
            $"{frequency} Hz {Db(analyzer.ToneLevelDbfs(index))} dBFS (lowest {Db(analyzer.MinToneLevelDbfs(index))})"));
        output.WriteLine(
            $"{name,-11} {monitor.Description}: {tones}; {analyzer.LevelBlocks / 10.0:F1} s measured, glitches {analyzer.Glitches}{GlitchTimes(analyzer)}, " +
            $"largest prediction error {analyzer.MaxErrorRatio * 100:F2} % of peak, recording discontinuities {monitor.Discontinuities}");
    }

    // Where the glitches were, in seconds from the start of the analysis.
    private static string GlitchTimes(ToneAnalyzer analyzer) => analyzer.Glitches switch
    {
        0 => string.Empty,
        1 => $" (at {Seconds(analyzer.FirstGlitchFrame)} s)",
        _ => $" (first at {Seconds(analyzer.FirstGlitchFrame)} s, last at {Seconds(analyzer.LastGlitchFrame)} s)",
    };

    private static string Seconds(long frames) =>
        ((double)frames / AudioEngineFormat.SampleRate).ToString("F2", CultureInfo.InvariantCulture);

    private static string Priority(int priority) => priority == int.MinValue ? "n/a" : priority.ToString(CultureInfo.InvariantCulture);
}
