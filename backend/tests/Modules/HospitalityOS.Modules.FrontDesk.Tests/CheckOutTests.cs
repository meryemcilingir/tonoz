using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;

namespace HospitalityOS.Modules.FrontDesk.Tests;

/// <summary>Task 1.11: check-out (F6) atomic with Billing and Reservations (ADR-0016, ADR-0020), early departure (F7).</summary>
public sealed class CheckOutTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task F6_balance_not_zero_is_refused_and_nothing_changes()
    {
        var (hotel, stay, folio) = await InHouseAsync(nights: 1);
        await ChargeAsync(hotel, folio, "40");

        var refused = await CheckOutAsync(hotel, stay);

        Assert.Equal("billing.balance_not_zero", refused.Code);
        Assert.Equal("InHouse", (await StayAsync(hotel, stay)).GetProperty("status").GetString());
        Assert.Equal("Open", (await FolioAsync(hotel, folio)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task F6_paid_stay_checks_out_with_a_closed_folio_that_rejects_new_postings()
    {
        var (hotel, stay, folio) = await InHouseAsync(nights: 1);
        await ChargeAsync(hotel, folio, "40");
        await hotel.Desk.PostJsonAsync($"/api/folios/{folio}/payments", new { amount = new { amount = "40", currency = "EUR" }, method = "Cash" }, Token, Key());

        var checkedOut = await CheckOutAsync(hotel, stay);
        var late = await ChargeAsync(hotel, folio, "5");

        Assert.Equal(HttpStatusCode.OK, checkedOut.Status);
        Assert.Equal("CheckedOut", checkedOut.Body.GetProperty("status").GetString());
        Assert.Equal("Closed", (await FolioAsync(hotel, folio)).GetProperty("status").GetString());
        Assert.Equal("billing.folio_closed", late.Code);
        Assert.Equal("Vacant", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT state FROM frontdesk.room_occupancy WHERE room_id = @r", Token, ("r", hotel.Hotel.Type("DBL").RoomIds[0])));
        Assert.Single(await database.EventsAsync("billing", "billing.folio-closed", hotel.Hotel.Tenant.TenantId, Token));
        var checkedOutEvent = Assert.Single(await database.EventsAsync("frontdesk", "frontdesk.stay-checked-out", hotel.Hotel.Tenant.TenantId, Token));
        Assert.True(checkedOutEvent.GetProperty("early").GetBoolean()); // left on the arrival day of a one-night stay
    }

    [Fact]
    public async Task F7_early_check_out_releases_the_remaining_nights_and_checks_the_reservation_out()
    {
        var (hotel, stay, _) = await InHouseAsync(nights: 3);
        var reservationId = (await StayAsync(hotel, stay)).GetProperty("reservationId").GetGuid();

        // ADR-0020: in the check-out's own transaction — read right after the response, nothing to wait for.
        await CheckOutAsync(hotel, stay);
        var reservation = await hotel.ReservationAsync(reservationId, Token);

        Assert.Equal("CheckedOut", reservation.GetProperty("status").GetString());
        Assert.Empty(reservation.GetProperty("lines")[0].GetProperty("rooms").EnumerateArray()); // the segment ended
        Assert.Equal("0,0,0", await SoldAsync(hotel, hotel.Today, hotel.Today.AddDays(1), hotel.Today.AddDays(2)));
    }

    [Fact]
    public async Task F7_check_out_then_immediate_booking_for_the_same_night_succeeds()
    {
        // DBL ×3: the guest in room 0 for three nights, the other two rooms sold for tonight — the type is sold out.
        var (hotel, stay, _) = await InHouseAsync(nights: 3);
        await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);
        await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);
        Assert.Equal("reservations.no_availability", (await BookTonightAsync(hotel)).Code);

        var checkedOut = await CheckOutAsync(hotel, stay);
        var booked = await BookTonightAsync(hotel); // the very next request: the released night is sellable at once

        Assert.Equal(HttpStatusCode.OK, checkedOut.Status);
        Assert.Equal(HttpStatusCode.Created, booked.Status);
        Assert.Equal("3", await SoldAsync(hotel, hotel.Today));
    }

    [Fact]
    public async Task F7_check_out_then_immediate_walk_in_to_the_same_room_succeeds()
    {
        var (hotel, stay, _) = await InHouseAsync(nights: 3);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];

        var checkedOut = await CheckOutAsync(hotel, stay);
        // The room's segment ended and its nights were released with the check-out (R6, R1); housekeeping may still
        // be on its way, hence the documented override (F1).
        var walkIn = await hotel.Desk.PostJsonAsync(
            "/api/stays/walk-in",
            new
            {
                roomId = room,
                departure = hotel.Today.AddDays(1),
                ratePlanId = hotel.Rates.BasePlanId,
                adults = 2,
                children = 0,
                booker = new { firstName = "Ada", lastName = "Lovelace", language = "en", vipLevel = 0 },
                overrideReason = "Guest takes the room before the final clean",
            },
            Token,
            Key());

        Assert.Equal(HttpStatusCode.OK, checkedOut.Status);
        Assert.Equal(HttpStatusCode.Created, walkIn.Status);
    }

    [Fact]
    public async Task ADR0020_check_out_failing_in_Reservations_leaves_the_stay_in_house_and_the_nights_sold()
    {
        var (hotel, stay, folio) = await InHouseAsync(nights: 3);
        await using (await FaultInjection.FailOnAsync(database, "reservations.reservations", "UPDATE", hotel.Hotel.Tenant.TenantId, Token))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await CheckOutAsync(hotel, stay)).Status);
        }

        Assert.Equal("InHouse", (await StayAsync(hotel, stay)).GetProperty("status").GetString());
        Assert.Equal("Open", (await FolioAsync(hotel, folio)).GetProperty("status").GetString());
        Assert.Equal("1,1,1", await SoldAsync(hotel, hotel.Today, hotel.Today.AddDays(1), hotel.Today.AddDays(2)));
        Assert.Empty(await database.EventsAsync("frontdesk", "frontdesk.stay-checked-out", hotel.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task ADR0016_check_out_failing_in_FrontDesk_leaves_the_folio_open()
    {
        var (hotel, stay, folio) = await InHouseAsync(nights: 1);
        await using (await FaultInjection.FailOnAsync(database, "frontdesk.stays", "UPDATE", hotel.Hotel.Tenant.TenantId, Token))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await CheckOutAsync(hotel, stay)).Status);
        }

        Assert.Equal("Open", (await FolioAsync(hotel, folio)).GetProperty("status").GetString());
        Assert.Empty(await database.EventsAsync("billing", "billing.folio-closed", hotel.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task ADR0016_check_out_failing_in_Billing_leaves_the_stay_in_house()
    {
        var (hotel, stay, _) = await InHouseAsync(nights: 1);
        await using (await FaultInjection.FailOnAsync(database, "billing.folios", "UPDATE", hotel.Hotel.Tenant.TenantId, Token))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await CheckOutAsync(hotel, stay)).Status);
        }

        Assert.Equal("InHouse", (await StayAsync(hotel, stay)).GetProperty("status").GetString());
        Assert.Equal("Occupied", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT state FROM frontdesk.room_occupancy WHERE room_id = @r", Token, ("r", hotel.Hotel.Type("DBL").RoomIds[0])));
    }

    [Fact]
    public async Task Housekeeping_supervisor_may_not_check_out()
    {
        var (hotel, stay, _) = await InHouseAsync(nights: 1);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);

        var response = await supervisor.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Key());

        Assert.Equal(HttpStatusCode.Forbidden, response.Status);
    }

    private async Task<(StayHotel Hotel, Guid Stay, Guid Folio)> InHouseAsync(int nights)
    {
        var hotel = await database.StayHotelAsync(Token);
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], nights, cancellationToken: Token);
        // Known flaky (observability-and-testing.md): this check-in once answered without a stay; the message names the answer.
        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(checkedIn.Status == HttpStatusCode.Created, $"check-in in the arrange step: {checkedIn}");
        var stay = checkedIn.Body.GetProperty("id").GetGuid();
        // Billing opens the folio from the check-in event, within seconds. It used to take 60 s when a test host that was
        // being disposed had claimed the event (its lease kept it); a stopping processor now hands it back at once.
        var folio = await Eventually.UntilAsync(() => hotel.Desk.GetJsonAsync($"/api/folios?stayId={stay}", Token), response => response.Status == HttpStatusCode.OK, Token, TimeSpan.FromSeconds(30));
        if (folio.Status != HttpStatusCode.OK)
        {
            Assert.Fail($"The folio of the stay was not opened within 30 s: {folio}{Environment.NewLine}{await OutboxDiagnostics.DescribeAsync(database.SuperuserConnectionString, stay.ToString(), TestClock.Now, Token)}");
        }

        return (hotel, stay, folio.Body.GetProperty("id").GetGuid());
    }

    private static string Key() => Guid.NewGuid().ToString("N");

    private static Task<ApiResponse> CheckOutAsync(StayHotel hotel, Guid stay) => hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Key());

    private static Task<ApiResponse> BookTonightAsync(StayHotel hotel) =>
        hotel.Desk.PostJsonAsync(
            "/api/reservations",
            new
            {
                arrival = hotel.Today,
                departure = hotel.Today.AddDays(1),
                source = "Phone",
                booker = new { firstName = "Grace", lastName = "Hopper", language = "en", vipLevel = 0 },
                lines = new[] { new { roomTypeId = hotel.Type("DBL"), ratePlanId = hotel.Rates.BasePlanId, adults = 2, children = 0 } },
            },
            Token,
            Key());

    private static Task<ApiResponse> ChargeAsync(StayHotel hotel, Guid folio, string amount) =>
        hotel.Desk.PostJsonAsync($"/api/folios/{folio}/charges", new { amount = new { amount, currency = "EUR" }, description = "Minibar", category = "FoodAndBeverage" }, Token, Key());

    private static async Task<JsonElement> StayAsync(StayHotel hotel, Guid stay) => (await hotel.Desk.GetJsonAsync($"/api/stays/{stay}", Token)).Body;

    private static async Task<JsonElement> FolioAsync(StayHotel hotel, Guid folio) => (await hotel.Desk.GetJsonAsync($"/api/folios/{folio}", Token)).Body;

    private async Task<string> SoldAsync(StayHotel hotel, params DateOnly[] nights)
    {
        var sold = new List<int>();
        foreach (var night in nights)
        {
            sold.Add(await SqlHelpers.ScalarAsync<int>(
                database.SuperuserConnectionString,
                "SELECT sold FROM reservations.room_type_inventory WHERE room_type_id = @type AND date = @date",
                Token,
                ("type", hotel.Type("DBL")),
                ("date", night)));
        }

        return string.Join(',', sold);
    }
}
