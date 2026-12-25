using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HospitalityOS.Modules.Guests.Tests;

/// <summary>
/// Task 3.7 against the real API and PostgreSQL: profiles linked in the booking transaction (ADR-0025, e-mail AND last
/// name), department-limited views (matrix note 7 — housekeeping never reads food allergies, contact data or consents),
/// opt-in consents where the latest decision wins, the guest's own consents in the guest app, the stay history from
/// events, and GDPR erasure across profile, booker snapshot and history.
/// </summary>
public sealed class GuestTests(PostgresFixture database)
{
    private static int _nights;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Booking_links_the_same_guest_only_when_email_and_last_name_match()
    {
        var hotel = await database.StayHotelAsync(Token);
        var email = $"guest-{Guid.NewGuid():N}@example.test";

        var first = await BookAsync(hotel, "Grace", "Çelik-Öztürk", email);
        var again = await BookAsync(hotel, "Grace", "celik ozturk", email.ToUpperInvariant());
        var colleague = await BookAsync(hotel, "Alan", "Turing", email); // same agency address, another person
        var noEmail = await BookAsync(hotel, "Grace", "Çelik-Öztürk", null);

        var guestFirst = await GuestOfAsync(hotel, first);
        Assert.Equal(guestFirst, await GuestOfAsync(hotel, again));
        var guestColleague = await GuestOfAsync(hotel, colleague);
        Assert.NotEqual(guestFirst, guestColleague);
        Assert.NotEqual(guestFirst, await GuestOfAsync(hotel, noEmail));

        // The e-mail-only match is flagged for a manual merge later, never merged automatically.
        var colleagueView = (await hotel.Desk.GetJsonAsync($"/api/guests/{guestColleague}", Token)).Body;
        Assert.Equal(guestFirst, colleagueView.GetProperty("possibleDuplicateOf").GetGuid());
        Assert.Equal(JsonValueKind.Null, (await hotel.Desk.GetJsonAsync($"/api/guests/{guestFirst}", Token)).Body.GetProperty("possibleDuplicateOf").ValueKind);

        // The reservation event names the guest (additive GuestId) and the reservation keeps the link.
        Assert.Equal(guestFirst, await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT booker_guest_id FROM reservations.reservations WHERE id = @r", Token, ("r", first)));
    }

    [Fact]
    public async Task Housekeeping_cannot_read_food_allergies_contact_data_or_consents()
    {
        var hotel = await database.StayHotelAsync(Token);
        var email = $"guest-{Guid.NewGuid():N}@example.test";
        var guest = await GuestOfAsync(hotel, await BookAsync(hotel, "Ada", "Lovelace", email, phone: "+90 555 000 11 22"));
        await AddAsync(hotel, guest, "Pillow", null, null, "Two firm pillows");
        await AddAsync(hotel, guest, "Allergy", "Room", null, "Feathers / down");
        await AddAsync(hotel, guest, "Allergy", "Food", null, "Peanuts");
        await AddAsync(hotel, guest, "Dietary", null, null, "Vegan");
        await AddAsync(hotel, guest, "Note", null, "Housekeeping", "Prefers service after 11:00");
        await AddAsync(hotel, guest, "Note", null, "FoodAndBeverage", "Birthday cake on day two");
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/consents", new { type = "Marketing", granted = true }, Token)).Status);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var service = await database.SignInAsync(hotel.Hotel.Tenant, "SRV", Token);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);

        foreach (var client in new[] { housekeeper, supervisor })
        {
            var response = await client.GetJsonAsync($"/api/guests/{guest}", Token);
            var raw = response.Body.GetRawText();
            Assert.Equal(HttpStatusCode.OK, response.Status);
            Assert.Equal(["Feathers / down", "Prefers service after 11:00", "Two firm pillows"], Values(response.Body));
            Assert.DoesNotContain("Peanuts", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Vegan", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(email, raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("555 000 11 22", raw, StringComparison.Ordinal);
            Assert.Equal(JsonValueKind.Null, response.Body.GetProperty("consents").ValueKind);
            Assert.Equal(JsonValueKind.Null, response.Body.GetProperty("history").ValueKind);
        }

        // F&B service: food allergies, dietary needs and their notes — not the room's, not the contact data.
        var serviceView = await service.GetJsonAsync($"/api/guests/{guest}", Token);
        Assert.Equal(["Birthday cake on day two", "Peanuts", "Vegan"], Values(serviceView.Body));
        Assert.DoesNotContain(email, serviceView.Body.GetRawText(), StringComparison.OrdinalIgnoreCase);

        // The kitchen has no guests.view at all (matrix); the front desk sees everything.
        Assert.Equal(HttpStatusCode.Forbidden, (await kitchen.GetJsonAsync($"/api/guests/{guest}", Token)).Status);
        var desk = (await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body;
        Assert.Equal(6, desk.GetProperty("preferences").GetArrayLength());
        Assert.Equal(email, desk.GetProperty("email").GetString());

        // Search answers the same way: housekeeping cannot find a guest by e-mail.
        Assert.Empty((await housekeeper.GetJsonAsync($"/api/guests?search={Uri.EscapeDataString(email)}", Token)).Body.EnumerateArray());
        Assert.Single((await hotel.Desk.GetJsonAsync($"/api/guests?search={Uri.EscapeDataString(email)}", Token)).Body.EnumerateArray());

        // Housekeeping cannot write preferences either (front office only).
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.PostJsonAsync($"/api/guests/{guest}/preferences", new { category = "Pillow", value = "x" }, Token)).Status);
    }

    [Fact]
    public async Task Allergies_must_be_tagged_food_or_room()
    {
        var hotel = await database.StayHotelAsync(Token);
        var guest = await GuestOfAsync(hotel, await BookAsync(hotel, "Ada", "Lovelace", null));

        var untagged = await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/preferences", new { category = "Allergy", value = "Latex" }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, untagged.Status);
        Assert.Equal("request.validation_failed", untagged.Code);
    }

    [Fact]
    public async Task Consents_are_opt_in_the_latest_decision_wins_and_the_guest_decides_in_the_app()
    {
        var hotel = await database.StayHotelAsync(Token);
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], cancellationToken: Token);
        var guest = await GuestOfAsync(hotel, booking.ReservationId);

        // Nothing decided: every consent is "not given", with no source.
        var initial = Consents((await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body);
        Assert.All(initial, consent => Assert.False(consent.GetProperty("granted").GetBoolean()));
        Assert.All(initial, consent => Assert.Equal(JsonValueKind.Null, consent.GetProperty("source").ValueKind));

        // Reception records the guest's word; then the guest withdraws it in the app — the latest wins, with its source.
        await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/consents", new { type = "AiProcessing", granted = true }, Token);
        var staffDecision = Consent((await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body, "AiProcessing");
        Assert.True(staffDecision.GetProperty("granted").GetBoolean());
        Assert.Equal("Staff", staffDecision.GetProperty("source").GetString());
        Assert.NotEqual(JsonValueKind.Null, staffDecision.GetProperty("recordedBy").ValueKind);

        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        var stay = checkedIn.Body.GetProperty("id").GetGuid();
        using var app = await GuestAppAsync(hotel, stay);
        var mine = await Eventually.UntilAsync(() => app.GetJsonAsync("/api/guest/consents", Token), response => response.Status == HttpStatusCode.OK, Token);
        Assert.True(mine.Body.EnumerateArray().Single(consent => consent.GetProperty("type").GetString() == "AiProcessing").GetProperty("granted").GetBoolean());

        var withdrawn = await app.PutJsonAsync("/api/guest/consents", new { type = "AiProcessing", granted = false }, Token);
        Assert.Equal(HttpStatusCode.OK, withdrawn.Status);
        var latest = Consent((await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body, "AiProcessing");
        Assert.False(latest.GetProperty("granted").GetBoolean());
        Assert.Equal("Guest", latest.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, latest.GetProperty("recordedBy").ValueKind);
    }

    [Fact]
    public async Task Stay_history_follows_booking_check_in_and_check_out()
    {
        var hotel = await database.StayHotelAsync(Token);
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], cancellationToken: Token);
        var guest = await GuestOfAsync(hotel, booking.ReservationId);
        var stay = (await hotel.CheckInAsync(booking, cancellationToken: Token)).Body.GetProperty("id").GetGuid();
        await Eventually.UntilAsync(() => hotel.Desk.GetJsonAsync($"/api/folios?stayId={stay}", Token), response => response.Status == HttpStatusCode.OK, Token);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Guid.NewGuid().ToString("N"))).Status);

        var history = await Eventually.UntilAsync(
            async () => (await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body.GetProperty("history").EnumerateArray().Select(entry => entry.GetProperty("kind").GetString()).ToList(),
            kinds => kinds.Count == 3,
            Token);
        Assert.Equal(["CheckedOut", "CheckedIn", "Booked"], history);
    }

    [Fact]
    public async Task Erasure_covers_the_profile_the_booker_snapshot_and_the_history()
    {
        var hotel = await database.StayHotelAsync(Token);
        var email = $"guest-{Guid.NewGuid():N}@example.test";
        var reservation = await BookAsync(hotel, "Ada", "Lovelace", email, phone: "+90 555 000 11 22");
        var guest = await GuestOfAsync(hotel, reservation);
        await AddAsync(hotel, guest, "Allergy", "Food", null, "Peanuts");
        await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/consents", new { type = "Marketing", granted = true }, Token);
        await Eventually.UntilAsync(() => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guests.stay_history WHERE guest_id = @g", Token, ("g", guest)), count => count > 0, Token);

        // Reception may not erase (guests.erase: owner and GM).
        Assert.Equal(HttpStatusCode.Forbidden, (await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/erasure", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await hotel.Manager.PostJsonAsync($"/api/guests/{guest}/erasure", new { }, Token)).Status);

        var profile = (await hotel.Desk.GetJsonAsync($"/api/guests/{guest}", Token)).Body;
        Assert.True(profile.GetProperty("erased").GetBoolean());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("email").ValueKind);
        Assert.Equal(0, profile.GetProperty("preferences").GetArrayLength());
        Assert.Empty(profile.GetProperty("history").EnumerateArray());
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guests.consents WHERE guest_id = @g", Token, ("g", guest)));

        // The booker snapshot in Reservations follows through the event.
        var booker = await Eventually.UntilAsync(
            async () => (await hotel.ReservationAsync(reservation, Token)).GetProperty("booker"),
            value => value.GetProperty("firstName").GetString() == "Erased",
            Token);
        Assert.Equal("Erased", booker.GetProperty("firstName").GetString());
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM reservations.reservations r WHERE r::text ILIKE '%' || @e || '%' OR r::text LIKE '%Lovelace%' OR r::text LIKE '%555 000%'",
            Token,
            ("e", email)));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM guests.profiles p WHERE p::text ILIKE '%' || @e || '%' OR p::text LIKE '%Lovelace%'",
            Token,
            ("e", email)));
    }

    [Fact]
    public async Task Another_tenants_guest_is_not_found()
    {
        var hotelA = await database.StayHotelAsync(Token);
        var hotelB = await database.StayHotelAsync(Token);
        var guestB = await GuestOfAsync(hotelB, await BookAsync(hotelB, "Ada", "Lovelace", null));

        Assert.Equal(HttpStatusCode.NotFound, (await hotelA.Desk.GetJsonAsync($"/api/guests/{guestB}", Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await hotelA.Desk.PostJsonAsync($"/api/guests/{guestB}/consents", new { type = "Marketing", granted = true }, Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await hotelA.Manager.PostJsonAsync($"/api/guests/{guestB}/erasure", new { }, Token)).Status);
    }

    // ---------- Helpers ----------

    private static async Task<Guid> BookAsync(StayHotel hotel, string firstName, string lastName, string? email, string? phone = null)
    {
        var response = await hotel.Desk.PostJsonAsync(
            "/api/reservations",
            new
            {
                arrival = hotel.Today.AddDays(3 + (Interlocked.Increment(ref _nights) % 50)),
                departure = hotel.Today.AddDays(4 + (_nights % 50)),
                source = "Phone",
                booker = new { firstName, lastName, email, phone, language = "en", vipLevel = 0 },
                lines = new[] { new { roomTypeId = hotel.Type("DBL"), ratePlanId = hotel.Rates.BasePlanId, adults = 2, children = 0 } },
            },
            Token,
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, response.Status);
        return response.Body.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> GuestOfAsync(StayHotel hotel, Guid reservationId)
    {
        var response = await hotel.Desk.GetJsonAsync($"/api/guests/by-reservation/{reservationId}", Token);
        Assert.Equal(HttpStatusCode.OK, response.Status);
        return response.Body.GetProperty("id").GetGuid();
    }

    private static async Task AddAsync(StayHotel hotel, Guid guest, string category, string? allergyTag, string? department, string value)
    {
        var response = await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/preferences", new { category, allergyTag, department, value }, Token);
        Assert.Equal(HttpStatusCode.Created, response.Status);
    }

    private static List<string?> Values(JsonElement view) =>
        [.. view.GetProperty("preferences").EnumerateArray().Select(preference => preference.GetProperty("value").GetString()).Order(StringComparer.Ordinal)];

    private static List<JsonElement> Consents(JsonElement view) => [.. view.GetProperty("consents").EnumerateArray()];

    private static JsonElement Consent(JsonElement view, string type) =>
        view.GetProperty("consents").EnumerateArray().Single(consent => consent.GetProperty("type").GetString() == type);

    /// <summary>The guest app of the stay: a check-in QR token exchanged for a guest JWT (ADR-0022).</summary>
    private static async Task<HttpClient> GuestAppAsync(StayHotel hotel, Guid stay)
    {
        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        var url = qr.Body.GetProperty("url").GetString()!;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        var client = hotel.Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        var session = await client.PostJsonAsync("/api/guest/sessions", new { token }, Token);
        Assert.Equal(HttpStatusCode.OK, session.Status);
        return client.WithBearer(session.Body.GetProperty("accessToken").GetString()!);
    }
}
