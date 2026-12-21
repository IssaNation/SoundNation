using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

public sealed class UpdateCheckScheduleTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheDefaultsAreSixtySecondsAndTwentyFourHours()
    {
        var schedule = new UpdateCheckSchedule(new FakeTimeProvider(Start));

        Assert.Equal(TimeSpan.FromSeconds(60), schedule.StartupDelay);
        Assert.Equal(TimeSpan.FromHours(24), schedule.Interval);
    }

    [Fact]
    public void TheFirstCheckEverIsSixtySecondsAfterStart()
    {
        var clock = new FakeTimeProvider(Start);
        var schedule = new UpdateCheckSchedule(clock);

        Assert.Equal(Start.AddSeconds(60), schedule.NextCheckAt(lastCheckUtc: null));
        Assert.Equal(TimeSpan.FromSeconds(60), schedule.DelayUntilNextCheck(null));

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(TimeSpan.FromSeconds(1), schedule.DelayUntilNextCheck(null));

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.Zero, schedule.DelayUntilNextCheck(null));
    }

    [Fact]
    public void ACheckLongAgoStillWaitsForTheStartupDelay()
    {
        var schedule = new UpdateCheckSchedule(new FakeTimeProvider(Start));

        Assert.Equal(Start.AddSeconds(60), schedule.NextCheckAt(Start.AddDays(-30)));
    }

    [Fact]
    public void ARecentCheckWaitsForTheRestOfTheInterval()
    {
        var clock = new FakeTimeProvider(Start);
        var schedule = new UpdateCheckSchedule(clock);
        var lastCheck = Start.AddHours(-3);

        Assert.Equal(lastCheck.AddHours(24), schedule.NextCheckAt(lastCheck));
        Assert.Equal(TimeSpan.FromHours(21), schedule.DelayUntilNextCheck(lastCheck));
    }

    [Fact]
    public void ACheckDuringThisRunWaitsAFullInterval()
    {
        var clock = new FakeTimeProvider(Start);
        var schedule = new UpdateCheckSchedule(clock);
        clock.Advance(TimeSpan.FromMinutes(1));
        var lastCheck = clock.GetUtcNow();

        Assert.Equal(TimeSpan.FromHours(24), schedule.DelayUntilNextCheck(lastCheck));

        clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal(TimeSpan.Zero, schedule.DelayUntilNextCheck(lastCheck));
    }

    [Fact]
    public void ALastCheckInTheFutureIsIgnored()
    {
        // The clock was set back after the check; waiting for a future time could mean never checking.
        var schedule = new UpdateCheckSchedule(new FakeTimeProvider(Start));

        Assert.Equal(Start.AddSeconds(60), schedule.NextCheckAt(Start.AddYears(1)));
    }

    [Fact]
    public void AnOverdueCheckHasNoNegativeDelay()
    {
        var clock = new FakeTimeProvider(Start);
        var schedule = new UpdateCheckSchedule(clock);
        clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal(TimeSpan.Zero, schedule.DelayUntilNextCheck(Start));
    }

    [Fact]
    public void CustomDelaysAreUsed()
    {
        var schedule = new UpdateCheckSchedule(new FakeTimeProvider(Start), TimeSpan.Zero, TimeSpan.FromMinutes(5));

        Assert.Equal(Start, schedule.NextCheckAt(null));
        Assert.Equal(Start.AddMinutes(4), schedule.NextCheckAt(Start.AddMinutes(-1)));
    }

    [Fact]
    public void InvalidDelaysAreRejected()
    {
        var clock = new FakeTimeProvider(Start);

        Assert.Throws<ArgumentOutOfRangeException>(() => new UpdateCheckSchedule(clock, TimeSpan.FromSeconds(-1), TimeSpan.FromHours(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UpdateCheckSchedule(clock, TimeSpan.Zero, TimeSpan.Zero));
    }
}
