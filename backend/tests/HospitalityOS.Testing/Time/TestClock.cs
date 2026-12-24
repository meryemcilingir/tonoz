using System.Diagnostics;
using System.Globalization;
using HospitalityOS.BuildingBlocks.Time;

namespace HospitalityOS.Testing.Time;

/// <summary>
/// The "now" of the whole test run: starts at a fixed instant and runs at real speed from there, so every test sees the
/// same day whatever the machine's date is, and time still passes (timeouts, expiry, outbox retries). Test code and the
/// API under test (<c>ApiFactory</c> registers <see cref="Shared"/> as its <see cref="IClock"/>) read the same instant;
/// tests never read <c>DateTime.UtcNow</c>, <c>DateTimeOffset.UtcNow</c>, <c>TimeProvider.System</c> or the database's
/// <c>now()</c> for anything that depends on the day (<c>TestClockGuardTests</c>).
/// </summary>
/// <remarks>
/// <see cref="DefaultStart"/> is an ordinary weekday morning in the test hotels' time zones (Istanbul 10:00, London
/// 08:00), outside every month the maintenance tests pin. <c>HOS_TEST_NOW</c> (ISO 8601, UTC) moves the start, e.g. to a
/// month end, 31 December or a daylight-saving change day (workflow <c>Backend on awkward dates</c>).
/// </remarks>
public sealed class TestClock : IClock
{
    public const string StartVariable = "HOS_TEST_NOW";

    /// <summary>Wednesday 12 June 2030, 07:00 UTC.</summary>
    public static readonly DateTimeOffset DefaultStart = new(2030, 6, 12, 7, 0, 0, TimeSpan.Zero);

    // Monotonic: a jump of the machine's wall clock (or a faked system date) does not move the test clock.
    private static readonly long _startedAt = Stopwatch.GetTimestamp();

    private TestClock()
    {
    }

    /// <summary>The run's start instant: <c>HOS_TEST_NOW</c> when set, otherwise <see cref="DefaultStart"/>.</summary>
    public static DateTimeOffset Start { get; } = ParseStart(Environment.GetEnvironmentVariable(StartVariable));

    /// <summary>The clock of the run, shared by test code and every API host that does not replace it.</summary>
    public static TestClock Shared { get; } = new();

    /// <summary>The current instant of the run (UTC).</summary>
    public static DateTimeOffset Now => Shared.UtcNow;

    public DateTimeOffset UtcNow => Start + Stopwatch.GetElapsedTime(_startedAt);

    /// <summary>The run's current local date in <paramref name="timeZoneId"/> (the test hotels' "today").</summary>
    public static DateOnly LocalToday(string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);

    /// <summary>A <see cref="TimeProvider"/> on the run's clock (for code that takes one, such as the virtual clock).</summary>
    public static TimeProvider AsTimeProvider() => new Provider();

    private static DateTimeOffset ParseStart(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? DefaultStart
            : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private sealed class Provider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
