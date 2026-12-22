using SoundNation.Audio.Wasapi;

namespace SoundNation.Audio.Tests;

/// <summary>
/// Releasing something shared only when no call is inside it.
/// </summary>
public sealed class SharedUseTests
{
    private int _releases;

    [Fact]
    public void ItIsReleasedAtOnceWhenNobodyIsInside()
    {
        var use = new SharedUse(() => _releases++);
        use.Enter();
        use.Leave();
        Assert.Equal(0, _releases);

        use.GiveUp();
        use.GiveUp();

        Assert.Equal(1, _releases);
        Assert.Throws<ObjectDisposedException>(use.Enter);
    }

    [Fact]
    public void ItWaitsForTheLastCallToLeave()
    {
        var use = new SharedUse(() => _releases++);
        use.Enter();
        use.Enter();

        // One of the calls found that the audio service is gone.
        use.GiveUp();
        use.Leave();
        Assert.Equal(0, _releases);

        use.Leave();
        Assert.Equal(1, _releases);
    }
}
