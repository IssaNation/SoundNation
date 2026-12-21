namespace SoundNation.Audio.Tests;

public sealed class PeakMeterTests
{
    [Fact]
    public void APeakShowsAtOnceAndFallsTwentyDecibelsPerSecond()
    {
        var meter = new PeakMeter();

        meter.Update(0.5f, 480);
        Assert.Equal(0.5f, meter.Peak);

        meter.Update(0f, 48000);
        Assert.Equal(0.05f, meter.Peak, 4);
    }

    [Fact]
    public void AHigherPeakReplacesAFallingOne()
    {
        var meter = new PeakMeter();
        meter.Update(0.2f, 480);

        meter.Update(0.7f, 480);

        Assert.Equal(0.7f, meter.Peak);
    }

    [Fact]
    public void TakeMaxPeakReturnsTheHighestSinceTheLastTake()
    {
        var meter = new PeakMeter();
        meter.Update(0.3f, 480);
        meter.Update(0.6f, 480);
        meter.Update(0.1f, 480);

        Assert.Equal(0.6f, meter.TakeMaxPeak());
        Assert.Equal(0f, meter.TakeMaxPeak());
    }

    [Fact]
    public void InvalidPeaksAreIgnored()
    {
        var meter = new PeakMeter();

        meter.Update(float.NaN, 480);
        meter.Update(-0.4f, 480);

        Assert.Equal(0.4f, meter.Peak);
    }

    [Fact]
    public void UpdatingAndReadingDoNotAllocate()
    {
        var meter = new PeakMeter();

        var allocated = TestAudio.AllocatedBytes(() =>
        {
            meter.Update(0.5f, 480);
            _ = meter.Peak;
            _ = meter.TakeMaxPeak();
        });

        Assert.Equal(0, allocated);
    }
}
