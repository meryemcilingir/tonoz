using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.Reservations.Tests;

/// <summary>Task 1.5: create reservation — R1 (incl. 20 parallel requests for the last room), R2, R3, R9, E5.</summary>
public sealed class ReservationTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Booking_consumes_each_night_but_not_the_departure_and_snapshots_prices_and_policy()
    {
        var booking = await HotelAsync();
        var arrival = booking.Today.AddDays(7);

        var created = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, nights: 2, plan: booking.Rates.DerivedPlanId), Token, Key());

        Assert.Equal(HttpStatusCode.Created, created.Status);
        var reservation = created.Body;
        Assert.Matches("^[2-9A-HJKMNP-Z]{8}$", reservation.GetProperty("confirmationNumber").GetString());
        Assert.Equal("Confirmed", reservation.GetProperty("status").GetString());
        var line = reservation.GetProperty("lines")[0];
        Assert.Equal("NRF", line.GetProperty("ratePlanCode").GetString());
        Assert.Equal(["85.0000", "85.0000"], line.GetProperty("nights").EnumerateArray().Select(night => night.GetProperty("amount").GetProperty("amount").GetString()));
        Assert.Equal("170.0000", reservation.GetProperty("total").GetProperty("amount").GetString());
        Assert.Equal("FLEX", line.GetProperty("cancellationPolicy").GetProperty("code").GetString());
        Assert.Equal($"/api/reservations/{reservation.GetProperty("id").GetGuid()}", created.Headers.Location!.OriginalString);
        Assert.Equal("1,1,0", await SoldAsync(booking, arrival, arrival.AddDays(1), arrival.AddDays(2)));
    }

    [Fact]
    public async Task R1_parallel_bookings_for_last_room_only_one_succeeds()
    {
        var booking = await HotelAsync(rooms: 1);
        var arrival = booking.Today.AddDays(14);
        var body = Body(booking, arrival, nights: 2);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => booking.Client.PostJsonAsync("/api/reservations", body, Token, Key())));

        Assert.Single(responses, response => response.Status == HttpStatusCode.Created);
        Assert.All(
            responses.Where(response => response.Status != HttpStatusCode.Created),
            response => Assert.Equal("reservations.no_availability", response.Code));
        Assert.Equal("1,1", await SoldAsync(booking, arrival, arrival.AddDays(1)));
        Assert.Equal(1L, await ReservationCountAsync(booking));
    }

    [Fact]
    public async Task R1_a_stay_with_one_sold_out_night_consumes_nothing()
    {
        var booking = await HotelAsync(rooms: 1);
        var arrival = booking.Today.AddDays(20);
        await database.SetSoldAsync(booking.Hotel.Type("DBL").Id, arrival.AddDays(2), 1, Token);

        var response = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, nights: 3), Token, Key());

        Assert.Equal("reservations.no_availability", response.Code);
        Assert.Equal("0,0,1", await SoldAsync(booking, arrival, arrival.AddDays(1), arrival.AddDays(2)));
        Assert.Equal(0L, await ReservationCountAsync(booking));
    }

    [Fact]
    public async Task R1_two_rooms_in_one_reservation_count_twice_and_need_two_rooms()
    {
        var booking = await HotelAsync(rooms: 2);
        var arrival = booking.Today.AddDays(9);
        var line = new { roomTypeId = booking.Hotel.Type("DBL").Id, ratePlanId = booking.Rates.BasePlanId, adults = 2, children = 0 };

        var twoRooms = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 1, lines: [line, line]), Token, Key());
        var oneMore = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 1), Token, Key());

        Assert.Equal(HttpStatusCode.Created, twoRooms.Status);
        Assert.Equal("200.0000", twoRooms.Body.GetProperty("total").GetProperty("amount").GetString());
        Assert.Equal("reservations.no_availability", oneMore.Code);
        Assert.Equal("2", await SoldAsync(booking, arrival));
    }

    [Fact]
    public async Task E5_same_key_replays_the_booking_once_and_a_different_body_is_refused()
    {
        var booking = await HotelAsync();
        var arrival = booking.Today.AddDays(30);
        var key = Key();

        var first = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 1), Token, key);
        var replay = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 1), Token, key);
        var reused = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 2), Token, key);
        var missing = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 1), Token);

        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.Equal(first.Body.GetProperty("id").GetGuid(), replay.Body.GetProperty("id").GetGuid());
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal("idempotency.key_reused", reused.Code);
        Assert.Equal("idempotency.key_required", missing.Code);
        Assert.Equal("1", await SoldAsync(booking, arrival));
        Assert.Equal(1L, await ReservationCountAsync(booking));
    }

    [Fact]
    public async Task R3_later_rate_and_policy_changes_never_alter_an_existing_reservation()
    {
        var booking = await HotelAsync();
        var arrival = booking.Today.AddDays(5);
        var created = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, arrival, 2), Token, Key());
        using var manager = await database.SignInAsync(booking.Hotel.Tenant, "GM", Token);

        await manager.PutJsonAsync(
            $"/api/rate-plans/{booking.Rates.BasePlanId}/daily-rates",
            new { roomTypeIds = new[] { booking.Hotel.Type("DBL").Id }, from = arrival, to = arrival.AddDays(1), amount = RateTests.Money("999") },
            Token);
        await manager.PutJsonAsync(
            $"/api/cancellation-policies/{booking.Rates.PolicyId}",
            new { code = "FLEX", name = "Changed", freeUntilHoursBeforeArrival = 0, penaltyType = "Percent", penaltyValue = 100m },
            Token);
        var read = await booking.Client.GetJsonAsync($"/api/reservations/{created.Body.GetProperty("id").GetGuid()}", Token);

        var line = read.Body.GetProperty("lines")[0];
        Assert.Equal("200.0000", read.Body.GetProperty("total").GetProperty("amount").GetString());
        Assert.Equal(48, line.GetProperty("cancellationPolicy").GetProperty("freeUntilHoursBeforeArrival").GetInt32());
        Assert.Equal("FirstNight", line.GetProperty("cancellationPolicy").GetProperty("penaltyType").GetString());
    }

    [Fact]
    public async Task R9_a_party_above_the_maximum_occupancy_is_refused()
    {
        var booking = await HotelAsync();
        var line = new { roomTypeId = booking.Hotel.Type("DBL").Id, ratePlanId = booking.Rates.BasePlanId, adults = 2, children = 1 };

        var response = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(3), 1, lines: [line]), Token, Key());

        Assert.Equal("reservations.occupancy_exceeded", response.Code);
        Assert.Equal(0L, await ReservationCountAsync(booking));
    }

    [Fact]
    public async Task Unsellable_plans_missing_prices_past_arrivals_and_walk_ins_are_refused()
    {
        var booking = await HotelAsync();
        await InventoryApi.ExecuteAsync(database, "UPDATE reservations.rate_plans SET is_active = false WHERE id = @id", Token, ("id", booking.Rates.DerivedPlanId));

        var inactive = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(3), 1, plan: booking.Rates.DerivedPlanId), Token, Key());
        var unpriced = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(59), 3), Token, Key());
        var past = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(-1), 1), Token, Key());
        var walkIn = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(3), 1, source: "WalkIn"), Token, Key());
        var noNights = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(3), 0), Token, Key());

        Assert.Equal("reservations.rate_plan_not_sellable", inactive.Code);
        Assert.Equal("reservations.rate_not_available", unpriced.Code);
        Assert.Equal("reservations.arrival_in_the_past", past.Code);
        Assert.Equal(HttpStatusCode.BadRequest, walkIn.Status);
        Assert.Equal(HttpStatusCode.BadRequest, noNights.Status);
        Assert.Equal(0L, await ReservationCountAsync(booking));
    }

    [Fact]
    public async Task Created_event_is_published_without_personal_data()
    {
        var booking = await HotelAsync();
        var created = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(4), 1, vipLevel: 2), Token, Key());

        var events = await database.EventsAsync("reservations", "reservations.reservation-created", booking.Hotel.Tenant.TenantId, Token);

        var payload = Assert.Single(events);
        Assert.Equal(created.Body.GetProperty("id").GetGuid(), payload.GetProperty("reservationId").GetGuid());
        Assert.True(payload.GetProperty("vip").GetBoolean());
        // The booker is linked to a guest profile in the booking transaction (task 3.7, GU1): the event carries its id, never its data.
        Assert.NotEqual(Guid.Empty, payload.GetProperty("guestId").GetGuid());
        var text = payload.GetRawText();
        Assert.DoesNotContain("Lovelace", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ada@example.test", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Housekeeping_supervisor_may_view_but_not_book()
    {
        var booking = await HotelAsync();
        var created = await booking.Client.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(4), 1), Token, Key());
        using var supervisor = await database.SignInAsync(booking.Hotel.Tenant, "HKS", Token);

        var book = await supervisor.PostJsonAsync("/api/reservations", Body(booking, booking.Today.AddDays(4), 1), Token, Key());
        var read = await supervisor.GetJsonAsync($"/api/reservations/{created.Body.GetProperty("id").GetGuid()}", Token);

        Assert.Equal(HttpStatusCode.Forbidden, book.Status);
        Assert.Equal(HttpStatusCode.OK, read.Status);
    }

    internal sealed record Booking(HttpClient Client, SeededHotel Hotel, SeededRates Rates, DateOnly Today);

    private async Task<Booking> HotelAsync(int rooms = 3)
    {
        var hotel = await database.SeedHotelAsync(await database.CreateTenantAsync(Token), Token, roomTypes: [("DBL", 2, rooms)]);
        var today = RateSeed.LocalToday();
        await database.SeedInventoryAsync(hotel, today.AddDays(-2), today.AddDays(90), Token);
        var rates = await database.SeedRatesAsync(hotel, today.AddDays(-2), today.AddDays(60), Token);
        return new Booking(await database.SignInAsync(hotel.Tenant, "REC", Token), hotel, rates, today);
    }

    private static object Body(Booking booking, DateOnly arrival, int nights, Guid? plan = null, object[]? lines = null, string source = "Phone", int vipLevel = 0) => new
    {
        arrival,
        departure = arrival.AddDays(nights),
        source,
        booker = new { firstName = "Ada", lastName = "Lovelace", email = "ada@example.test", phone = "+44 20 7946 0000", language = "en", vipLevel },
        notes = "Late arrival",
        lines = lines ?? [new { roomTypeId = booking.Hotel.Type("DBL").Id, ratePlanId = plan ?? booking.Rates.BasePlanId, adults = 2, children = 0 }],
    };

    private static string Key() => Guid.NewGuid().ToString("N");

    /// <summary>Sold rooms per night, comma separated (e.g. "1,1,0").</summary>
    private async Task<string> SoldAsync(Booking booking, params DateOnly[] nights)
    {
        var sold = new List<int>();
        foreach (var night in nights)
        {
            sold.Add(await SqlHelpers.ScalarAsync<int>(
                database.SuperuserConnectionString,
                "SELECT sold FROM reservations.room_type_inventory WHERE room_type_id = @type AND date = @date",
                Token,
                ("type", booking.Hotel.Type("DBL").Id),
                ("date", night)));
        }

        return string.Join(',', sold);
    }

    private Task<long> ReservationCountAsync(Booking booking) =>
        SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM reservations.reservations WHERE tenant_id = @tenant",
            Token,
            ("tenant", booking.Hotel.Tenant.TenantId.Value));
}
