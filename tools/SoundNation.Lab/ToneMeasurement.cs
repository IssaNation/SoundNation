using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// What a recording or a clip holds of one short tone with silence around it.
/// </summary>
/// <param name="LevelDbfs">The tone's peak level.</param>
/// <param name="Frames">Its length, from the first to the last sample above half its peak.</param>
/// <param name="Glitches">The gaps and clicks inside it.</param>
internal readonly record struct ToneMeasurement(double LevelDbfs, int Frames, long Glitches)
{
    private const int Channels = AudioEngineFormat.ChannelCount;

    // The edges of the tone are no glitches, so this much is left out at either end. What is missing there
    // shows in the length.
    private const int EdgeFrames = AudioEngineFormat.SampleRate / 50;

    // The engine fades out the last 2 ms of a clip, so a tone that goes on to the end of its file gets
    // shorter by up to that much. A lost packet is 10 ms.
    private const int LengthToleranceFrames = AudioEngineFormat.SampleRate / 500;

    public static ToneMeasurement Of(ReadOnlySpan<float> interleavedStereo, int frequencyHz)
    {
        var peak = 0f;
        foreach (var sample in interleavedStereo)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        var threshold = peak / 2;
        var first = interleavedStereo.IndexOfAnyExceptInRange(-threshold, threshold) / Channels;
        var frames = (interleavedStereo.LastIndexOfAnyExceptInRange(-threshold, threshold) / Channels) - first + 1;
        if (peak == 0 || frames <= 2 * EdgeFrames)
        {
            return new(double.NegativeInfinity, 0, 0);
        }

        var analyzer = new ToneAnalyzer([frequencyHz]);
        analyzer.Process(interleavedStereo.Slice((first + EdgeFrames) * Channels, (frames - (2 * EdgeFrames)) * Channels));

        // A sine's peak is 3 dB above its RMS level, which does not depend on single samples as the peak does.
        return new(analyzer.RmsDbfs + (10 * Math.Log10(2)), frames, analyzer.Glitches);
    }

    /// <summary>Checks that this is the whole of another tone, played with a gain.</summary>
    public bool IsWhole(ToneMeasurement source, double gainDb) =>
        Math.Abs(LevelDbfs - source.LevelDbfs - gainDb) <= 1
        && Math.Abs(Frames - source.Frames) <= LengthToleranceFrames
        && Glitches <= source.Glitches;

    /// <summary>Describes this tone next to the one that was played.</summary>
    public string Describe(ToneMeasurement source) =>
        $"{AudioReport.Db(LevelDbfs)} dBFS, {Glitches} glitches, {Frames - source.Frames:+0;-0;0} samples";
}
