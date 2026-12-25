using System.Globalization;
using System.Net;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.IntegrationTests;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>
/// S1–S3 on a host with its own clock: due times are real minutes from creation (owner, 2026-12-25), unaffected by the
/// property's time zone, a daylight-saving change or the business date; each escalation level fires once (S3) however
/// often and concurrently the sweep runs; H4's welfare signal once per DND period.
/// </summary>
public sealed class SlaTests(PostgresFixture database)
{
    public static TheoryData<string, string> Instants => new()
    {
        // London springs forward at 01:00 UTC: the local wall clock jumps from 00:50 to 02:10 while 20 minutes pass.
        { "Europe/London", "2031-03-30T00:50:00Z" },

        // London falls back at 01:00 UTC: 01:50 BST → 01:10 GMT, the local wall clock goes backwards.
        { "Europe/London", "2031-10-26T00:50:00Z" },

        // 23:50 in Istanbul: the request is due on the next local calendar day.
        { "Europe/Istanbul", "2030-06-12T20:50:00Z" },

        // Far from UTC: 23:55 in Auckland on the night New Zealand's daylight saving ends (03:00 → 02:00 at 14:00 UTC).
        { "Pacific/Auckland", "2031-04-05T10:55:00Z" },
    };

    [Theory]
    [MemberData(nameof(Instants))]
    public async Task S1_due_time_is_real_minutes_across_time_zones_midnight_and_daylight_saving_changes(string timeZoneId, string startUtc)
    {
        var start = DateTimeOffset.Parse(startUtc, CultureInfo.InvariantCulture);
        var clock = ClockAt(start);
        await using var api = await ClockedApiAsync(database, clock);
        var (tenant, room, staff) = await SeededGuestAsync(api, timeZoneId, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime));

        var created = await StaffRequestAsync(staff, new { category = "Towels", roomId = room });
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        var request = Id(created.Body);
        Assert.Equal(start, Instant(created.Body, "createdAt"));
        Assert.Equal(start.AddMinutes(20), Instant(created.Body, "dueAt"));

        clock.Advance(TimeSpan.FromMinutes(19));
        Assert.True((await SweepAsync(api, tenant)).IsSuccess);
        Assert.Empty(await EventsForAsync(database, tenant, "guestservices.sla-breached", request));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True((await SweepAsync(api, tenant)).IsSuccess);
        var breached = Assert.Single(await EventsForAsync(database, tenant, "guestservices.sla-breached", request));
        Assert.Equal(1, breached.GetProperty("minutesLate").GetInt32());
        var row = Find(await QueueAsync(staff), request);
        Assert.Equal(start.AddMinutes(21), Instant(row, "breachedAt"));
        Assert.Equal(1, row.GetProperty("escalationLevel").GetInt32());
    }

    [Fact]
    public async Task S1_a_business_date_change_does_not_move_or_reset_the_sla_clock()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var hotel = await database.StayHotelAsync(Token, api: api);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await InHouseAsync(hotel, room);
        var created = await StaffRequestAsync(hotel.Desk, new { category = "Towels", roomId = room });
        var request = Id(created.Body);
        var due = Instant(Find(await QueueAsync(hotel.Manager), request), "dueAt"); // as stored (PostgreSQL keeps microseconds)

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        var day = await hotel.Manager.GetJsonAsync("/api/business-day", Token);
        Assert.Equal(hotel.Today.AddDays(1).ToString("O", CultureInfo.InvariantCulture), day.Body.GetProperty("date").GetString());

        Assert.Equal(due, Instant(Find(await QueueAsync(hotel.Manager), request), "dueAt"));
        clock.Advance(TimeSpan.FromMinutes(21));
        Assert.True((await SweepAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Single(await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.sla-breached", request));
    }

    [Fact]
    public async Task S3_each_escalation_level_fires_once_under_repeated_and_concurrent_sweeps()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var hotel = await database.StayHotelAsync(Token, api: api);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await InHouseAsync(hotel, room);
        var request = Id((await StaffRequestAsync(hotel.Desk, new { category = "Towels", roomId = room })).Body);
        var finished = Id((await StaffRequestAsync(hotel.Desk, new { category = "Other", roomId = room, description = "Answered at once" })).Body);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PostJsonAsync($"/api/guest-services/requests/{finished}/completion", new { }, Token)).Status);

        // Past due (20 min) and past level 2 (due + 30 min).
        clock.Advance(TimeSpan.FromMinutes(51));
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SweepAsync(api, hotel.Hotel.Tenant)));
        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.True((await SweepAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.True((await SweepAsync(api, hotel.Hotel.Tenant)).IsSuccess);

        Assert.Single(await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.sla-breached", request));
        var levels = (await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.request-escalated", request))
            .Select(payload => payload.GetProperty("level").GetInt32())
            .Order()
            .ToList();
        Assert.Equal([1, 2], levels);
        Assert.Equal(2L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.request_escalations WHERE request_id = @r", Token, ("r", request)));
        Assert.Equal(2, Find(await QueueAsync(hotel.Manager), request).GetProperty("escalationLevel").GetInt32());

        // A completed request never breaches.
        Assert.Empty(await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.sla-breached", finished));
        Assert.Empty(await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.request-escalated", finished));

        // Level 1 tells housekeeping's supervisors (the GM holds hk.tasks.assign), level 2 front office management.
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = 'request-escalated'", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count >= 2,
            Token);

        // S3 across a reopen: the new clock may breach again, but the levels already fired never fire again.
        Assert.Equal(HttpStatusCode.OK, (await hotel.Manager.PostJsonAsync($"/api/guest-services/requests/{request}/completion", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Manager.PostJsonAsync($"/api/guest-services/requests/{request}/reopening", new { }, Token)).Status);
        clock.Advance(TimeSpan.FromMinutes(60));
        Assert.True((await SweepAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Equal(2, (await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.sla-breached", request)).Count);
        Assert.Equal(2, (await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.request-escalated", request)).Count);
    }

    [Fact]
    public async Task H4_two_days_of_do_not_disturb_signal_one_welfare_check_per_period()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var hotel = await database.StayHotelAsync(Token, api: api);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await InHouseAsync(hotel, room);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PutJsonAsync($"/api/guest-services/room-privacy/{room}", new { state = "DoNotDisturb" }, Token)).Status);

        clock.Advance(TimeSpan.FromDays(1));
        Assert.True((await WelfareAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Empty(await WelfareEventsAsync(hotel, room));

        clock.Advance(TimeSpan.FromDays(1));
        await Task.WhenAll(WelfareAsync(api, hotel.Hotel.Tenant), WelfareAsync(api, hotel.Hotel.Tenant));
        Assert.True((await WelfareAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Single(await WelfareEventsAsync(hotel, room));

        // A new DND period counts from its own start.
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PutJsonAsync($"/api/guest-services/room-privacy/{room}", new { state = "None" }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PutJsonAsync($"/api/guest-services/room-privacy/{room}", new { state = "DoNotDisturb" }, Token)).Status);
        Assert.True((await WelfareAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Single(await WelfareEventsAsync(hotel, room));
        clock.Advance(TimeSpan.FromDays(2));
        Assert.True((await WelfareAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Equal(2, (await WelfareEventsAsync(hotel, room)).Count);
    }

    private async Task<IReadOnlyList<System.Text.Json.JsonElement>> WelfareEventsAsync(StayHotel hotel, Guid room) =>
        [.. (await database.EventsAsync("guestservices", "guestservices.welfare-check-due", hotel.Hotel.Tenant.TenantId, Token)).Where(payload => payload.GetProperty("roomId").GetGuid() == room)];

    /// <summary>
    /// A hotel in <paramref name="timeZoneId"/> with an in-house stay seeded in SQL (the host's clock may be years away from
    /// the run's seeded inventory), and a manager's client with a token issued on the run's clock.
    /// </summary>
    private async Task<(SeededTenant Tenant, Guid Room, HttpClient Staff)> SeededGuestAsync(ApiFactory api, string timeZoneId, DateOnly localToday)
    {
        var tenant = await database.CreateTenantAsync(Token);
        var hotel = await database.SeedHotelAsync(tenant, Token, timeZoneId: timeZoneId);
        var rates = await database.SeedRatesAsync(hotel, localToday.AddDays(-1), localToday.AddDays(3), Token);
        var reservation = await database.SeedReservationAsync(hotel, rates, localToday, Token);
        await database.SeedStayAsync(hotel, reservation, localToday, Token);
        var manager = await database.CreateStaffAsync(tenant, "GM", Token);
        var staff = api.CreateClientWithClaims(
            (AuthClaimTypes.Subject, manager.UserId.ToString()),
            (TenantClaimTypes.TenantId, tenant.TenantId.ToString()),
            (TenantClaimTypes.PropertyId, tenant.PropertyId.ToString()));
        return (tenant, hotel.RoomTypes[0].RoomIds[0], staff);
    }
}
