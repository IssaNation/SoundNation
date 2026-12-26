using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.Platform.Windows.Tests.Graphics;

public sealed class NvidiaCardsTests
{
    private const ulong Gigabyte = 1 << 30;

    [Theory]
    [InlineData(12080, 8, 9, 16, NvidiaCheck.Suitable)]
    [InlineData(12000, 6, 1, 4, NvidiaCheck.Suitable)]
    [InlineData(13000, 12, 0, 8, NvidiaCheck.Suitable)]
    [InlineData(11080, 8, 9, 16, NvidiaCheck.OldDriver)]
    [InlineData(12080, 5, 2, 8, NvidiaCheck.TooSmall)]
    [InlineData(12080, 7, 5, 3, NvidiaCheck.TooSmall)]
    public void ACardHasToBeNewAndLargeEnough(int cuda, int major, int minor, int gigabytes, NvidiaCheck expected) =>
        Assert.Equal(expected, NvidiaCards.Judge(cuda, [(new(major, minor), (ulong)gigabytes * Gigabyte)]));

    [Fact]
    public void OneOfSeveralCardsIsEnough() =>
        Assert.Equal(NvidiaCheck.Suitable, NvidiaCards.Judge(12080, [(new(5, 2), 2 * Gigabyte), null, (new(8, 6), 8 * Gigabyte)]));

    [Fact]
    public void ACardThatDoesNotSayMayStillDo()
    {
        Assert.Equal(NvidiaCheck.Unknown, NvidiaCards.Judge(12080, [(new(5, 2), 2 * Gigabyte), null]));
        Assert.Equal(NvidiaCheck.None, NvidiaCards.Judge(12080, []));
    }

    // Whatever this PC has, asking for it is no error.
    [Fact]
    public void TheDriverIsAsked() => Assert.True(Enum.IsDefined(NvidiaCards.Check()));
}
