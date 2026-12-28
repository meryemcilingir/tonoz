using System.Globalization;
using HospitalityOS.Modules.Concierge.Features;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>The concierge log counts the property's calendar days, not UTC days (owner, 2026-12-28).</summary>
public sealed class LogDayTests
{
    [Theory]
    [InlineData("Europe/Istanbul", "2030-06-12T21:30:00Z", "2030-06-13")]
    [InlineData("Europe/Istanbul", "2030-06-12T20:59:00Z", "2030-06-12")]
    [InlineData("Pacific/Auckland", "2030-06-12T13:00:00Z", "2030-06-13")]
    [InlineData("America/New_York", "2030-06-13T02:00:00Z", "2030-06-12")]
    public void A7_a_message_counts_on_the_propertys_calendar_day(string zone, string instant, string day) =>
        Assert.Equal(DateOnly.Parse(day, CultureInfo.InvariantCulture), LocalDays.Of(DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture), zone));

    [Fact]
    public void A7_a_property_day_starts_at_local_midnight_in_utc()
    {
        var start = LocalDays.Start(new DateOnly(2030, 6, 13), "Europe/Istanbul");

        Assert.Equal(new DateTimeOffset(2030, 6, 12, 21, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(TimeSpan.Zero, start.Offset);
    }
}
