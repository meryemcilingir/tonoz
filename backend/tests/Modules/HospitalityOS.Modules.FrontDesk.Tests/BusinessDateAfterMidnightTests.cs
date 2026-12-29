using System.Globalization;
using System.Net;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.FrontDesk.Tests;

/// <summary>
/// F8 (owner, 2026-12-29): the front desk works on the business date, not the calendar date. Between midnight and the
/// night audit a walk-in or a same-day booking belongs to the business date (last night) and is priced for it; after
/// the audit the business date has moved and the same rule holds for the new one.
/// </summary>
public sealed class BusinessDateAfterMidnightTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task F8_at_02_00_before_the_night_audit_the_desk_books_and_walks_in_for_the_business_date_and_after_it_for_the_next()
    {
        var clock = new FakeClock(TestClock.Now);
        // A fake-clock host never processes the shared outbox (its clock moves hours ahead); the shared host delivers the
        // events, so Reservations' copy of the business date comes from FrontDesk's events as in production.
        await using var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        var hotel = await database.StayHotelAsync(Token, api: api);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var day = hotel.Today;

        // The first check-in opens the business day; FrontDesk tells the modules that keep a copy of it.
        var stay = await hotel.CheckInAsync(await hotel.ArrivalAsync(rooms[0], nights: 2, cancellationToken: Token), cancellationToken: Token);
        Assert.True(stay.Status == HttpStatusCode.Created, stay.ToString());
        var started = Assert.Single(await database.EventsAsync("frontdesk", "frontdesk.business-day-started", hotel.Hotel.Tenant.TenantId, Token));
        Assert.Equal(Iso(day), started.GetProperty("businessDate").GetString());
        Assert.Equal(day, await Eventually.UntilAsync(() => CopyAsync(hotel), copy => copy == day, Token));

        // 02:00 the next calendar day, the night audit has not run: the business date is still last night.
        clock.Set(At(day.AddDays(1), new TimeOnly(2, 0)));
        Assert.Equal(Iso(day), (await hotel.Desk.GetJsonAsync("/api/business-day", Token)).Body.GetProperty("date").GetString());

        var search = await SearchAsync(hotel, day);
        Assert.True(search.Status == HttpStatusCode.OK, search.ToString());
        var lateArrival = await hotel.BookAsync(day, nights: 1, lastName: "Lovelace", cancellationToken: Token);
        Assert.Equal(Iso(day), (await hotel.ReservationAsync(lateArrival.ReservationId, Token)).GetProperty("arrival").GetString());

        var walkIn = await WalkInAsync(hotel, rooms[1], departure: day.AddDays(1));
        Assert.True(walkIn.Status == HttpStatusCode.Created, walkIn.ToString());
        var walkedIn = await hotel.ReservationAsync(walkIn.Body.GetProperty("reservationId").GetGuid(), Token);
        Assert.Equal(Iso(day), walkedIn.GetProperty("arrival").GetString());
        var night = Assert.Single(walkedIn.GetProperty("lines")[0].GetProperty("nights").EnumerateArray()); // priced and sold for last night
        Assert.Equal(Iso(day), night.GetProperty("date").GetString());

        // The night audit moves the business date to the calendar date; last night is in the past now.
        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        Assert.Equal("Completed", audit.Body.GetProperty("status").GetString());
        var next = day.AddDays(1);
        // The fake-clock host wrote its events due at 02:00 tomorrow by the run's clock; the shared host delivers them now.
        await DueNowAsync(hotel, "frontdesk");
        await DueNowAsync(hotel, "reservations");
        Assert.Equal(next, await Eventually.UntilAsync(() => CopyAsync(hotel), copy => copy == next, Token));

        Assert.Equal("reservations.arrival_in_the_past", (await SearchAsync(hotel, day)).Code);
        Assert.Equal(HttpStatusCode.OK, (await SearchAsync(hotel, next)).Status);
        var nextWalkIn = await WalkInAsync(hotel, rooms[2], departure: next.AddDays(1));
        Assert.True(nextWalkIn.Status == HttpStatusCode.Created, nextWalkIn.ToString());
        Assert.Equal(Iso(next), (await hotel.ReservationAsync(nextWalkIn.Body.GetProperty("reservationId").GetGuid(), Token)).GetProperty("arrival").GetString());
    }

    private static DateTimeOffset At(DateOnly date, TimeOnly time)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        var local = date.ToDateTime(time);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private Task<int?> DueNowAsync(StayHotel hotel, string schema) =>
        SqlHelpers.ScalarAsync<int?>(
            database.SuperuserConnectionString,
            $"UPDATE \"{schema}\".outbox_messages SET next_attempt_at = @now WHERE tenant_id = @t AND status = 'Pending' AND next_attempt_at > @now",
            Token,
            ("now", TestClock.Now),
            ("t", hotel.Hotel.Tenant.TenantId.Value));

    private static string Iso(DateOnly date) => date.ToString("O", CultureInfo.InvariantCulture);

    private Task<DateOnly?> CopyAsync(StayHotel hotel) =>
        SqlHelpers.ScalarAsync<DateOnly?>(
            database.SuperuserConnectionString,
            "SELECT date FROM reservations.business_dates WHERE property_id = @p",
            Token,
            ("p", hotel.Hotel.Tenant.PropertyId.Value));

    private static Task<ApiResponse> SearchAsync(StayHotel hotel, DateOnly arrival) =>
        hotel.Desk.GetJsonAsync($"/api/availability?arrival={Iso(arrival)}&departure={Iso(arrival.AddDays(1))}&adults=1", Token);

    private static Task<ApiResponse> WalkInAsync(StayHotel hotel, Guid room, DateOnly departure) =>
        hotel.Desk.PostJsonAsync(
            "/api/stays/walk-in",
            new
            {
                roomId = room,
                departure,
                ratePlanId = hotel.Rates.BasePlanId,
                adults = 1,
                children = 0,
                booker = new { firstName = "Alan", lastName = "Turing", language = "en", vipLevel = 0 },
            },
            Token,
            Guid.NewGuid().ToString("N"));
}
