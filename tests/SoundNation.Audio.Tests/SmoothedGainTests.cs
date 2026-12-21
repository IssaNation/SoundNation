using SoundNation.Audio.Mixing;

namespace SoundNation.Audio.Tests;

public sealed class SmoothedGainTests
{
    [Fact]
    public void AChangeIsSpreadEvenlyAcrossTheBlock()
    {
        var gain = new SmoothedGain(0f);
        var source = TestAudio.Constant(4, 1f);
        var destination = new float[8];

        gain.MixInto(source, destination, 1f);

        Assert.Equal([0.25f, 0.25f, 0.5f, 0.5f, 0.75f, 0.75f, 1f, 1f], destination);
        Assert.Equal(1f, gain.Current);
    }

    [Fact]
    public void ASteadyGainScalesAndAdds()
    {
        var gain = new SmoothedGain(0.5f);
        var source = TestAudio.Constant(3, 0.8f);
        var destination = TestAudio.Constant(3, 0.1f);

        gain.MixInto(source, destination, 0.5f);

        Assert.All(destination, sample => Assert.Equal(0.5f, sample, 6));
    }

    [Fact]
    public void ASteadyZeroGainAddsNothing()
    {
        var gain = new SmoothedGain(0f);
        var destination = TestAudio.Constant(3, 0.1f);

        gain.MixInto(TestAudio.Constant(3, 1f), destination, 0f);

        Assert.All(destination, sample => Assert.Equal(0.1f, sample));
    }
}
