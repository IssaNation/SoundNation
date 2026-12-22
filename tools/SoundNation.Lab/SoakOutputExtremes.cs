using SoundNation.Audio;

namespace SoundNation.Lab;

/// <summary>The extremes of one output over a whole soak.</summary>
internal sealed class SoakOutputExtremes
{
    private double _maxInterval = double.NaN;
    private double _minHeadroom = double.NaN;
    private double _minLatency = double.NaN;
    private double _maxLatency = double.NaN;
    private double _minQueue = double.NaN;
    private double _maxQueue = double.NaN;
    private double _minCorrection = double.NaN;
    private double _maxCorrection = double.NaN;

    public void Add(OutputStatistics statistics)
    {
        _maxInterval = Max(_maxInterval, statistics.MaxCallbackIntervalMilliseconds);
        _minHeadroom = Min(_minHeadroom, statistics.MinHeadroomMilliseconds);
        _minLatency = Min(_minLatency, statistics.MinLatencyMilliseconds);
        _maxLatency = Max(_maxLatency, statistics.MaxLatencyMilliseconds);
        var queue = statistics.MicrophoneQueue;
        if (queue.IsRunning)
        {
            _minQueue = Min(_minQueue, queue.MinLevelMilliseconds);
            _maxQueue = Max(_maxQueue, queue.MaxLevelMilliseconds);
            _minCorrection = Min(_minCorrection, queue.CorrectionPpm);
            _maxCorrection = Max(_maxCorrection, queue.CorrectionPpm);
        }
    }

    public void Write(TextWriter output, string name, OutputStatistics final)
    {
        output.WriteLine(
            $"{name,-11} buffer {AudioReport.Ms(final.BufferMilliseconds)} ms; callbacks {final.Callbacks}, underruns {final.Underruns}, " +
            $"late {final.LateCallbacks} (longest gap {AudioReport.Ms(_maxInterval)} ms), least headroom {AudioReport.Ms(_minHeadroom)} ms; " +
            $"write-to-endpoint latency {AudioReport.Ms(_minLatency)} to {AudioReport.Ms(_maxLatency)} ms; " +
            $"audio thread priority {final.AudioThreadPriority}, allocated {final.AudioThreadAllocatedBytes} B; opened {final.Endpoint.Opens}x, lost {final.Endpoint.Losses}x");
        if (!double.IsNaN(_minQueue))
        {
            var queue = final.MicrophoneQueue;
            output.WriteLine(
                $"{string.Empty,-11} microphone queue level {AudioReport.Ms(_minQueue)} to {AudioReport.Ms(_maxQueue)} ms (target {AudioReport.Ms(queue.TargetMilliseconds)}); " +
                $"correction {AudioReport.Ppm(_minCorrection)} to {AudioReport.Ppm(_maxCorrection)} ppm at the reports, {AudioReport.Ppm(queue.CorrectionPpm)} at the end; " +
                $"underruns {queue.Underruns}, resyncs {queue.Resyncs}");
        }
    }

    private static double Min(double current, double value) =>
        double.IsNaN(value) ? current : double.IsNaN(current) ? value : Math.Min(current, value);

    private static double Max(double current, double value) =>
        double.IsNaN(value) ? current : double.IsNaN(current) ? value : Math.Max(current, value);
}
