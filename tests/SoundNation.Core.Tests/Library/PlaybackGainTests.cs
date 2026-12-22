using SoundNation.Core.Library;

namespace SoundNation.Core.Tests.Library;

public class PlaybackGainTests
{
    [Theory]
    [InlineData(-23.0, -10.0, 5.0)] // plain boost
    [InlineData(-40.0, -20.0, 12.0)] // the boost limit
    [InlineData(-30.0, -8.0, 7.0)] // a boost stopped by the true peak
    [InlineData(-10.0, -0.5, -8.0)] // plain cut
    [InlineData(-18.5, 0.3, -1.3)] // a peak above the ceiling makes a cut out of a boost
    public void NormalizationAimsForTheTargetWithinItsLimits(double lufs, double peak, double expected) =>
        Assert.Equal(expected, PlaybackGain.NormalizationDb(Measured(lufs, peak), -18), 9);

    [Fact]
    public void AnUnmeasuredOrSilentSoundIsNotNormalized()
    {
        Assert.Equal(0, PlaybackGain.NormalizationDb(null, -18));
        Assert.Equal(0, PlaybackGain.NormalizationDb(new SoundAnalysis { TruePeakDbtp = -70 }, -18));
    }

    [Theory]
    [InlineData(double.NaN, -18)]
    [InlineData(5, PlaybackGain.MaxTargetLufs)]
    [InlineData(-90, PlaybackGain.MinTargetLufs)]
    public void ATargetOutOfRangeIsBroughtIntoRange(double given, double used) =>
        Assert.Equal(used - -20, PlaybackGain.NormalizationDb(Measured(-20, -30), given), 9);

    [Fact]
    public void TheVolumeIsAddedToTheNormalization()
    {
        var sound = Measured(-24, -20);

        Assert.Equal(1f, PlaybackGain.Linear(sound, -6, normalize: true), 5);
        Assert.Equal(0.501187f, PlaybackGain.Linear(sound, -6, normalize: false), 5);
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(-200)]
    [InlineData(double.NegativeInfinity)]
    public void TheLowestVolumeIsSilent(double volumeDb) =>
        Assert.Equal(0f, PlaybackGain.Linear(Measured(-24, -20), volumeDb, normalize: true));

    [Fact]
    public void AVolumeThatIsNotANumberCountsAsZeroDb() =>
        Assert.Equal(1f, PlaybackGain.Linear(null, double.NaN, normalize: true));

    [Fact]
    public void TheLargestGainStaysInsideTheEnginesRange() =>
        Assert.InRange(PlaybackGain.Linear(Measured(-60, -50), double.PositiveInfinity, normalize: true), 15.8f, 16f);

    private static SoundAnalysis Measured(double lufs, double peak) => new() { IntegratedLufs = lufs, TruePeakDbtp = peak };
}
