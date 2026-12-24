using System.Net;
using System.Text.Json;

namespace HospitalityOS.IntegrationTests;

/// <summary>A hotel ready for front-desk tests: structure, inventory and rates (SQL), a receptionist and a manager.</summary>
public sealed record StayHotel(PostgresFixture Database, ApiFactory Api, SeededHotel Hotel, SeededRates Rates, DateOnly Today, HttpClient Desk, HttpClient Manager)
{
    public Guid Type(string code) => Hotel.Type(code).Id;

    /// <summary>Books one room of <paramref name="type"/> for <c>[arrival, arrival + nights)</c> through the API (BAR, 2 adults, optional ETA "HH:mm:ss").</summary>
    public async Task<(Guid ReservationId, Guid LineId)> BookAsync(DateOnly arrival, int nights, string type = "DBL", string? expectedArrivalTime = null, string lastName = "Hopper", CancellationToken cancellationToken = default)
    {
        var response = await Desk.PostJsonAsync(
            "/api/reservations",
            new
            {
                arrival,
                departure = arrival.AddDays(nights),
                source = "Phone",
                expectedArrivalTime,
                booker = new { firstName = "Grace", lastName, language = "en", vipLevel = 1 },
                lines = new[] { new { roomTypeId = Type(type), ratePlanId = Rates.BasePlanId, adults = 2, children = 0 } },
            },
            cancellationToken,
            Guid.NewGuid().ToString("N"));
        Assert(response.Status == HttpStatusCode.Created, response);
        return (response.Body.GetProperty("id").GetGuid(), response.Body.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    public async Task AssignAsync((Guid ReservationId, Guid LineId) booking, Guid roomId, CancellationToken cancellationToken = default)
    {
        var response = await Desk.PutJsonAsync($"/api/reservations/{booking.ReservationId}/lines/{booking.LineId}/room", new { roomId, allowTypeChange = false }, cancellationToken);
        Assert(response.Status == HttpStatusCode.OK, response);
    }

    /// <summary>Books for today and assigns the room: ready to check in.</summary>
    public async Task<(Guid ReservationId, Guid LineId)> ArrivalAsync(Guid roomId, int nights = 2, string type = "DBL", string lastName = "Hopper", CancellationToken cancellationToken = default)
    {
        var booking = await BookAsync(Today, nights, type, cancellationToken: cancellationToken, lastName: lastName);
        await AssignAsync(booking, roomId, cancellationToken);
        return booking;
    }

    public Task<ApiResponse> CheckInAsync((Guid ReservationId, Guid LineId) booking, string? overrideReason = null, CancellationToken cancellationToken = default) =>
        Desk.PostJsonAsync("/api/stays", new { reservationId = booking.ReservationId, lineId = booking.LineId, overrideReason }, cancellationToken, Guid.NewGuid().ToString("N"));

    public async Task<JsonElement> ReservationAsync(Guid reservationId, CancellationToken cancellationToken = default) =>
        (await Desk.GetJsonAsync($"/api/reservations/{reservationId}", cancellationToken)).Body;

    private static void Assert(bool condition, ApiResponse response)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Scenario step failed: {response}");
        }
    }
}

public static class StayScenario
{
    /// <summary>A hotel (DBL ×3, STE ×2 by default) with 90 days of inventory and 60 days of BAR 100 / NRF −15 %, on <paramref name="api"/> (default: the shared API).</summary>
    public static async Task<StayHotel> StayHotelAsync(
        this PostgresFixture database,
        CancellationToken cancellationToken,
        ApiFactory? api = null,
        params (string Code, int MaxOccupancy, int Rooms)[] roomTypes)
    {
        ArgumentNullException.ThrowIfNull(database);
        api ??= database.Api;
        var hotel = await database.SeedHotelAsync(await database.CreateTenantAsync(cancellationToken), cancellationToken, roomTypes: roomTypes.Length == 0 ? [("DBL", 2, 3), ("STE", 3, 2)] : roomTypes);
        var today = RateSeed.LocalToday();
        await database.SeedInventoryAsync(hotel, today.AddDays(-2), today.AddDays(90), cancellationToken);
        var rates = await database.SeedRatesAsync(hotel, today.AddDays(-2), today.AddDays(60), cancellationToken);
        var desk = await database.SignInAsync(hotel.Tenant, "REC", cancellationToken, api: api);
        var manager = await database.SignInAsync(hotel.Tenant, "GM", cancellationToken, api: api);
        return new StayHotel(database, api, hotel, rates, today, desk, manager);
    }
}
