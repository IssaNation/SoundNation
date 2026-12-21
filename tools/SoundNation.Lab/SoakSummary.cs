using SoundNation.Audio;

namespace SoundNation.Lab;

/// <summary>
/// The extremes of a soak: the engine's min/max windows are reset after every report, so the
/// overall minimum and maximum are folded together here.
/// </summary>
internal sealed class SoakSummary
{
    private readonly SoakOutputExtremes _me = new();
    private readonly SoakOutputExtremes _others = new();

    public void Add(AudioEngineStatistics statistics)
    {
        _me.Add(statistics.Me);
        _others.Add(statistics.Others);
    }

    public void Write(TextWriter output, AudioEngineStatistics final, GcCounts gcTotal, GcMonitor gc)
    {
        output.WriteLine($"glitches    {final.GlitchCount} counted by the engine");
        _me.Write(output, "me", final.Me);
        _others.Write(output, "others", final.Others);
        if (final.Microphone.Packets > 0)
        {
            AudioReport.WriteMicrophone(output, final.Microphone);
        }

        output.WriteLine(
            $"{"gc",-11} gen0 {gcTotal.Gen0}, gen1 {gcTotal.Gen1}, gen2 {gcTotal.Gen2}; total pause {AudioReport.Ms(gcTotal.TotalPause.TotalMilliseconds)} ms; " +
            $"longest pause seen {AudioReport.Ms(gc.MaxPause.TotalMilliseconds)} ms{(gc.MaxPauseGeneration >= 0 ? $" (gen{gc.MaxPauseGeneration})" : string.Empty)}");
    }
}
