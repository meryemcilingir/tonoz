using System.Net;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.Guests.Tests;

/// <summary>
/// Rule GU4 as a legal record (owner, 2026-12-26): "the latest decision wins" is the highest database sequence, never
/// the timestamp. With the host's clock frozen, every decision carries the same <c>recorded_at</c>; they must still
/// resolve to one well-defined winner, and the history lists them in the sequence order.
/// </summary>
public sealed class ConsentOrderingTests(PostgresFixture database)
{
    private const int Decisions = 12;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GU4_decisions_at_the_same_instant_resolve_by_the_database_sequence_and_the_history_shows_that_order()
    {
        // Frozen three minutes behind the run: the shared host must still consume this host's events (contract note).
        var frozen = new FakeClock(TestClock.Now.AddMinutes(-3));
        await using var host = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(frozen)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await host.StartAsync();
        var hotel = await database.StayHotelAsync(Token, host);
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], cancellationToken: Token);
        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(checkedIn.Status == HttpStatusCode.Created, checkedIn.ToString());
        var stay = checkedIn.Body.GetProperty("id").GetGuid();
        var guest = await GuestOfAsync(hotel, booking.ReservationId);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guests.stay_history WHERE stay_id = @s", Token, ("s", stay)),
            count => count > 0,
            Token);
        using var app = await GuestAppAsync(hotel, stay);

        // Reception and the guest decide at the same instant, many times, in parallel: granted and withdrawn mixed.
        var responses = await Task.WhenAll(Enumerable.Range(0, Decisions).Select(index => index % 2 == 0
            ? hotel.Desk.PostJsonAsync($"/api/guests/{guest}/consents", new { type = "AiProcessing", granted = index % 4 == 0 }, Token)
            : app.PutJsonAsync("/api/guest/consents", new { type = "AiProcessing", granted = index % 4 == 1 }, Token)));
        Assert.All(responses, response => Assert.True(response.Status == HttpStatusCode.OK, response.ToString()));

        // The database's own order: every decision at the same instant, every sequence distinct.
        var stored = await StoredAsync(guest);
        Assert.Equal(Decisions, stored.Count);
        Assert.Single(stored.Select(row => row.RecordedAt).Distinct());
        Assert.Equal(Decisions, stored.Select(row => row.Sequence).Distinct().Count());

        // The shown decision is the one with the highest sequence; the history lists all of them newest first, in that order.
        var view = (await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body;
        var current = view.GetProperty("consents").EnumerateArray().Single(consent => consent.GetProperty("type").GetString() == "AiProcessing");
        var winner = stored[0];
        Assert.Equal(winner.Granted, current.GetProperty("granted").GetBoolean());
        Assert.Equal(winner.Source, current.GetProperty("source").GetString());

        var history = view.GetProperty("consentHistory").EnumerateArray().ToList();
        Assert.Equal(
            stored.Select(row => (row.Granted, row.Source)),
            history.Select(entry => (entry.GetProperty("granted").GetBoolean(), entry.GetProperty("source").GetString()!)));

        // Deterministic: read again (and as the guest) — the same winner, the same order.
        var again = (await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body;
        Assert.Equal(history.Select(entry => entry.GetRawText()), again.GetProperty("consentHistory").EnumerateArray().Select(entry => entry.GetRawText()));
        var mine = await app.GetJsonAsync("/api/guest/consents", Token);
        Assert.Equal(winner.Granted, mine.Body.EnumerateArray().Single(consent => consent.GetProperty("type").GetString() == "AiProcessing").GetProperty("granted").GetBoolean());
        hotel.Desk.Dispose();
    }

    private async Task<List<(long Sequence, bool Granted, string Source, DateTime RecordedAt)>> StoredAsync(Guid guest)
    {
        var rows = new List<(long, bool, string, DateTime)>();
        await using var connection = new Npgsql.NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new Npgsql.NpgsqlCommand("SELECT sequence, granted, source, recorded_at FROM guests.consents WHERE guest_id = @g AND type = 'AiProcessing' ORDER BY sequence DESC", connection);
        command.Parameters.AddWithValue("g", guest);
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetInt64(0), reader.GetBoolean(1), reader.GetString(2), reader.GetDateTime(3)));
        }

        return rows;
    }

    private static async Task<Guid> GuestOfAsync(StayHotel hotel, Guid reservationId)
    {
        var response = await Eventually.UntilAsync(() => hotel.Desk.GetJsonAsync($"/api/guests/by-reservation/{reservationId}", Token), found => found.Status == HttpStatusCode.OK, Token);
        return response.Body.GetProperty("id").GetGuid();
    }

    private static async Task<HttpClient> GuestAppAsync(StayHotel hotel, Guid stay)
    {
        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        Assert.True(qr.Status == HttpStatusCode.OK, qr.ToString());
        var url = qr.Body.GetProperty("url").GetString()!;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        var client = hotel.Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        var session = await client.PostJsonAsync("/api/guest/sessions", new { token }, Token);
        Assert.True(session.Status == HttpStatusCode.OK, session.ToString());
        return client.WithBearer(session.Body.GetProperty("accessToken").GetString()!);
    }
}
