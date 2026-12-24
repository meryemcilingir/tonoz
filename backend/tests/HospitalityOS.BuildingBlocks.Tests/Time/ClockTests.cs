using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Testing.Time;

namespace HospitalityOS.BuildingBlocks.Tests.Time;

public sealed class ClockTests
{
    [Fact]
    public void SystemClock_returns_utc_now_from_time_provider()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 9, 30, 0, TimeSpan.Zero);
        var clock = new SystemClock(new FixedTimeProvider(fixedNow));

        Assert.Equal(fixedNow, clock.UtcNow);
        Assert.Equal(TimeSpan.Zero, clock.UtcNow.Offset);
    }

    [Fact]
    public void SystemClock_default_uses_real_time_in_utc()
    {
        var before = DateTimeOffset.UtcNow;
        var now = new SystemClock().UtcNow;
        var after = DateTimeOffset.UtcNow;

        Assert.InRange(now, before, after);
        Assert.Equal(TimeSpan.Zero, now.Offset);
    }

    /// <summary>
    /// The "Backend on awkward dates" workflow moves the runner's clock (date -s) and names the date in
    /// <c>HOS_EXPECT_SYSTEM_DATE</c>: proves the fake reaches .NET, so a green run there means something. Elsewhere a no-op.
    /// </summary>
    [Fact]
    public void System_date_is_the_one_the_awkward_dates_workflow_set()
    {
        if (Environment.GetEnvironmentVariable("HOS_EXPECT_SYSTEM_DATE") is not { Length: > 0 } expected)
        {
            return;
        }

        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), DateOnly.FromDateTime(DateTime.UtcNow));
    }

    [Fact]
    public void Test_clock_starts_at_the_fixed_instant_and_runs()
    {
        var first = TestClock.Now;
        var second = TestClock.Now;

        Assert.True(first >= TestClock.Start && second >= first);
        Assert.Equal(TimeSpan.Zero, first.Offset);
        if (Environment.GetEnvironmentVariable(TestClock.StartVariable) is null)
        {
            Assert.Equal(TestClock.DefaultStart, TestClock.Start);
        }
    }

    [Fact]
    public void SystemClock_rejects_null_time_provider() =>
        Assert.Throws<ArgumentNullException>(() => new SystemClock(null!));

    [Fact]
    public void FakeClock_normalises_to_utc_and_advances()
    {
        var istanbul = new DateTimeOffset(2026, 12, 12, 3, 0, 0, TimeSpan.FromHours(3));
        var clock = new FakeClock(istanbul);

        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(new DateTimeOffset(2026, 12, 12, 1, 0, 0, TimeSpan.Zero), clock.UtcNow);
        Assert.Equal(TimeSpan.Zero, clock.UtcNow.Offset);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
