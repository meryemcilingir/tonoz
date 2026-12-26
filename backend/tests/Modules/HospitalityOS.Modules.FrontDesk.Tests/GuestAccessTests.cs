using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.FrontDesk.Tests;

/// <summary>
/// Task 3.1: guest access (G1–G4, ADR-0022) against the real API and PostgreSQL — the check-in QR and the static room
/// QR with last-name verification, revocation at check-out, and the break attempts of the owner's list: expired or
/// revoked tokens after check-out, a wrong surname, a token of another tenant or property, brute force on the surname
/// check, and the next guest of the same room reusing the QR.
/// </summary>
public sealed class GuestAccessTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------- G2 path a: the check-in QR ----------

    [Fact]
    public async Task G2a_check_in_qr_opens_the_guest_session_for_that_stay_only()
    {
        var (hotel, stay, _) = await InHouseAsync();

        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        var token = TokenOf(qr);
        var session = await ExchangeAsync(hotel.Api, token);
        var ownStay = await GuestGetAsync(hotel.Api, Jwt(session), "/api/guest/stay");

        Assert.Equal(HttpStatusCode.OK, qr.Status);
        Assert.Equal("no-store", qr.Headers.CacheControl?.ToString());
        Assert.StartsWith("<svg", qr.Body.GetProperty("qrSvg").GetString(), StringComparison.Ordinal);
        Assert.Contains("/enter#t=", qr.Body.GetProperty("url").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, session.Status);
        Assert.Equal(JsonValueKind.Null, session.Body.GetProperty("deviceToken").ValueKind);
        Assert.Equal(HttpStatusCode.OK, ownStay.Status);
        var deskView = await hotel.Desk.GetJsonAsync($"/api/stays/{stay}", Token);
        Assert.Equal(deskView.Body.GetProperty("roomNumber").GetString(), ownStay.Body.GetProperty("roomNumber").GetString());

        // G4 "hashed at rest": the database holds the SHA-256 only, never the token.
        var stored = await SqlHelpers.ScalarAsync<byte[]>(database.SuperuserConnectionString, "SELECT token_hash FROM frontdesk.guest_access_tokens WHERE stay_id = @s", Token, ("s", stay));
        Assert.Equal(GuestSecret.Hash(token), stored);
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM frontdesk.guest_access_tokens t WHERE position(convert_to(@token, 'UTF8') in t.token_hash) > 0 OR t::text LIKE '%' || @token || '%'",
            Token,
            ("token", token)));
    }

    [Fact]
    public async Task G2a_qr_needs_an_in_house_stay_and_the_check_in_permission()
    {
        var (hotel, stay, _) = await InHouseAsync();
        var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);

        var refused = await housekeeper.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        var unknown = await hotel.Desk.PostJsonAsync($"/api/stays/{Guid.CreateVersion7()}/guest-access", new { }, Token);

        Assert.Equal(HttpStatusCode.Forbidden, refused.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
    }

    [Fact]
    public async Task Guest_hotel_shows_the_name_times_and_time_zone_of_the_guests_property_only()
    {
        // Task 3.2: the guest app's hotel information comes from the JWT's property, never from the request.
        var (hotel, stay, _) = await InHouseAsync();
        var jwt = Jwt(await ExchangeAsync(hotel.Api, TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token))));

        var info = await GuestGetAsync(hotel.Api, jwt, "/api/guest/hotel");
        var settings = (await hotel.Manager.GetJsonAsync("/api/property-settings", Token)).Body;
        var staffCall = await hotel.Manager.GetJsonAsync("/api/guest/hotel", Token);

        Assert.Equal(HttpStatusCode.OK, info.Status);
        Assert.Equal("no-store", info.Headers.CacheControl?.ToString());
        Assert.False(string.IsNullOrWhiteSpace(info.Body.GetProperty("name").GetString()));
        Assert.Equal(settings.GetProperty("timeZoneId").GetString(), info.Body.GetProperty("timeZoneId").GetString());
        Assert.Equal(settings.GetProperty("checkOutTime").GetString(), info.Body.GetProperty("checkOutTime").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, staffCall.Status); // a staff token is not a guest
    }

    // ---------- G1: check-out revokes, at once ----------

    [Fact]
    public async Task G1_check_out_revokes_every_token_in_the_same_transaction()
    {
        var (hotel, stay, folio) = await InHouseAsync();
        var token = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));
        var jwt = Jwt(await ExchangeAsync(hotel.Api, token));
        Assert.Equal(HttpStatusCode.OK, (await GuestGetAsync(hotel.Api, jwt, "/api/guest/stay")).Status);

        await CheckOutAsync(hotel, stay, folio);

        // Read right after the response, nothing to wait for: the JWT is still unexpired, the access behind it is gone.
        var withJwt = await GuestGetAsync(hotel.Api, jwt, "/api/guest/stay");
        var exchangeAgain = await ExchangeAsync(hotel.Api, token);
        Assert.Equal(HttpStatusCode.Unauthorized, withJwt.Status);
        Assert.Equal("guest.access_ended", withJwt.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, exchangeAgain.Status);
        Assert.Equal("guest.access_invalid", exchangeAgain.Code);
        Assert.Equal("CheckedOut", await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString,
            "SELECT string_agg(DISTINCT revocation_reason, ',') FROM frontdesk.guest_access_tokens WHERE stay_id = @s AND revoked_at IS NOT NULL",
            Token,
            ("s", stay)));
    }

    [Fact]
    public async Task G1_reception_revokes_a_stays_guest_access()
    {
        var (hotel, stay, _) = await InHouseAsync();
        var token = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));
        var jwt = Jwt(await ExchangeAsync(hotel.Api, token));

        var revoked = await hotel.Desk.DeleteJsonAsync($"/api/stays/{stay}/guest-access", Token);

        Assert.Equal(HttpStatusCode.NoContent, revoked.Status);
        Assert.Equal("guest.access_ended", (await GuestGetAsync(hotel.Api, jwt, "/api/guest/stay")).Code);
        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, token)).Code);
    }

    [Fact]
    public async Task G1_expired_token_is_refused()
    {
        var (hotel, stay, _) = await InHouseAsync();
        var token = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));
        var jwt = Jwt(await ExchangeAsync(hotel.Api, token));

        await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "WITH changed AS (UPDATE frontdesk.guest_access_tokens SET expires_at = @now - interval '1 second' WHERE stay_id = @s RETURNING 1) SELECT count(*) FROM changed",
            Token,
            ("s", stay));

        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, token)).Code);
        Assert.Equal("guest.access_ended", (await GuestGetAsync(hotel.Api, jwt, "/api/guest/stay")).Code);
    }

    // ---------- G2 path b: the static room QR ----------

    [Fact]
    public async Task G2b_room_qr_with_the_bookers_last_name_gives_a_device_token_and_a_session()
    {
        var (hotel, _, _) = await InHouseAsync(lastName: "Çelik-Öztürk");
        var code = await RotateAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);

        var entry = await AnonymousPostAsync(hotel.Api, "/api/guest/room-entry", new { roomCode = code });
        var verified = await VerifyAsync(hotel.Api, code, "  celik ozturk ");
        var device = verified.Body.GetProperty("deviceToken").GetString()!;
        var again = await ExchangeAsync(hotel.Api, device);

        Assert.Equal("verify", entry.Body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, verified.Status);
        Assert.Equal(HttpStatusCode.OK, (await GuestGetAsync(hotel.Api, Jwt(verified), "/api/guest/stay")).Status);
        Assert.Equal(HttpStatusCode.OK, again.Status);
    }

    [Fact]
    public async Task G2b_wrong_surname_is_refused_and_recorded_without_the_name()
    {
        var (hotel, _, _) = await InHouseAsync(lastName: "Hopper");
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var code = await RotateAsync(hotel, room);

        var wrong = await VerifyAsync(hotel.Api, code, "Lovelace");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.Status);
        Assert.Equal("guest.verification_failed", wrong.Code);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM frontdesk.guest_verification_failures WHERE room_id = @r", Token, ("r", room)));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM frontdesk.guest_verification_failures f WHERE f::text ILIKE '%lovelace%'", Token));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM frontdesk.guest_access_tokens t JOIN frontdesk.stays s ON s.id = t.stay_id WHERE s.current_room_id = @r", Token, ("r", room)));
    }

    [Fact]
    public async Task G2b_room_without_a_guest_in_house_sends_the_guest_to_reception()
    {
        var hotel = await database.StayHotelAsync(Token);
        var code = await RotateAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[1]);

        var entry = await AnonymousPostAsync(hotel.Api, "/api/guest/room-entry", new { roomCode = code });
        var verify = await VerifyAsync(hotel.Api, code, "Hopper");

        Assert.Equal("no-stay", entry.Body.GetProperty("status").GetString());
        Assert.Equal("guest.no_stay_in_room", verify.Code);
    }

    [Fact]
    public async Task G2b_unknown_garbage_and_rotated_codes_are_unknown_rooms()
    {
        var (hotel, _, _) = await InHouseAsync();
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var old = await RotateAsync(hotel, room);
        var current = await RotateAsync(hotel, room);

        Assert.Equal("guest.room_unknown", (await VerifyAsync(hotel.Api, old, "Hopper")).Code); // the old card is dead
        Assert.Equal("guest.room_unknown", (await VerifyAsync(hotel.Api, GuestSecret.New(16), "Hopper")).Code);
        Assert.Equal("guest.room_unknown", (await VerifyAsync(hotel.Api, new string('x', 500), "Hopper")).Code);
        Assert.Equal(HttpStatusCode.OK, (await VerifyAsync(hotel.Api, current, "Hopper")).Status);
    }

    [Fact]
    public async Task G2b_room_codes_are_random_128_bit_secrets_stored_only_as_hashes()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var codes = new List<string>();
        foreach (var room in rooms)
        {
            codes.Add(await RotateAsync(hotel, room));
        }

        foreach (var (code, room) in codes.Zip(rooms))
        {
            // base64url of 16 random bytes: 22 characters, 128 bits.
            Assert.Equal(22, code.Length);
            Assert.Equal(16, Convert.FromBase64String(code.Replace('-', '+').Replace('_', '/') + "==").Length);
            Assert.Equal(GuestSecret.Hash(code), await SqlHelpers.ScalarAsync<byte[]>(database.SuperuserConnectionString, "SELECT static_qr_code_hash FROM property.rooms WHERE id = @r", Token, ("r", room)));

            // The raw code is nowhere: not in the room row, not in the audit log of the rotation.
            Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM property.rooms r WHERE r::text LIKE '%' || @c || '%'", Token, ("c", code)));
            Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM audit.audit_logs a WHERE a::text LIKE '%' || @c || '%'", Token, ("c", code)));
        }

        Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'property' AND table_name = 'rooms' AND column_name = 'static_qr_code'",
            Token));
    }

    // ---------- G3: room move ----------

    [Fact]
    public async Task G3_room_move_keeps_the_tokens_and_the_new_rooms_qr_finds_the_stay()
    {
        var (hotel, stay, _) = await InHouseAsync();
        var (from, to) = (hotel.Hotel.Type("DBL").RoomIds[0], hotel.Hotel.Type("DBL").RoomIds[1]);
        var oldRoom = await RotateAsync(hotel, from);
        var newRoom = await RotateAsync(hotel, to);
        var token = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));
        var jwt = Jwt(await ExchangeAsync(hotel.Api, token));

        var moved = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/room-move", new { roomId = to, reason = "Noise", allowTypeChange = false, overrideReason = "Guest waits" }, Token);

        Assert.Equal(HttpStatusCode.OK, moved.Status);
        Assert.Equal(HttpStatusCode.OK, (await GuestGetAsync(hotel.Api, jwt, "/api/guest/stay")).Status);
        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(hotel.Api, token)).Status);
        Assert.Equal("no-stay", (await AnonymousPostAsync(hotel.Api, "/api/guest/room-entry", new { roomCode = oldRoom })).Body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await VerifyAsync(hotel.Api, newRoom, "Hopper")).Status);
    }

    // ---------- Break attempts ----------

    [Fact]
    public async Task Break_next_guest_of_the_room_cannot_reuse_the_previous_guests_qr_or_tokens()
    {
        var (hotel, first, folio) = await InHouseAsync(lastName: "Hopper");
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var code = await RotateAsync(hotel, room);
        var printed = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{first}/guest-access", new { }, Token));
        var device = (await VerifyAsync(hotel.Api, code, "Hopper")).Body.GetProperty("deviceToken").GetString()!;
        await CheckOutAsync(hotel, first, folio);

        var next = await hotel.CheckInAsync(await hotel.ArrivalAsync(room, cancellationToken: Token, lastName: "Lovelace"), overrideReason: "Cleaning confirmed by phone", cancellationToken: Token);
        var nextStay = next.Body.GetProperty("id").GetGuid();

        // The left-behind check-in QR and the previous guest's phone are dead; the previous guest's name no longer fits.
        Assert.Equal(HttpStatusCode.Created, next.Status);
        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, printed)).Code);
        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, device)).Code);
        Assert.Equal("guest.verification_failed", (await VerifyAsync(hotel.Api, code, "Hopper")).Code);

        // The same room QR with the new guest's name opens the new stay — and only that one.
        var verified = await VerifyAsync(hotel.Api, code, "Lovelace");
        Assert.Equal(HttpStatusCode.OK, verified.Status);
        Assert.Equal(nextStay.ToString(), ClaimOf(Jwt(verified), "stay"));
    }

    [Fact]
    public async Task Break_brute_force_on_the_surname_locks_the_room_across_ips_and_unlocks_after_the_window()
    {
        var clock = new FakeClock(TestClock.Now);
        // A fake-clock host never processes the shared outbox (its clock moves 15 minutes ahead); the shared host does.
        await using var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        var (hotel, _, _) = await InHouseAsync(api: api, lastName: "Hopper");
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var code = await RotateAsync(hotel, room);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal("guest.verification_failed", (await VerifyAsync(api, code, $"Guess{attempt}")).Code);
        }

        // Sixth attempt — even with the right name — is refused; the lock is per room, not per client.
        var locked = await VerifyAsync(api, code, "Hopper");
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.Status);
        Assert.Equal("guest.verification_throttled", locked.Code);
        Assert.True(int.Parse(locked.Headers.RetryAfter!.ToString(), System.Globalization.CultureInfo.InvariantCulture) is > 0 and <= 900);
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM frontdesk.guest_access_tokens t JOIN frontdesk.stays s ON s.id = t.stay_id WHERE s.current_room_id = @r", Token, ("r", room)));

        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.OK, (await VerifyAsync(api, code, "Hopper")).Status);
    }

    [Fact]
    public async Task G4_a_locked_room_does_not_block_the_check_in_qr_or_a_verified_device()
    {
        var (hotel, stay, _) = await InHouseAsync(lastName: "Hopper");
        var code = await RotateAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        var device = (await VerifyAsync(hotel.Api, code, "Hopper")).Body.GetProperty("deviceToken").GetString()!;
        await LockAsync(hotel, code);

        // The room's verification is locked (someone guessed names on its card) …
        Assert.Equal("guest.verification_throttled", (await VerifyAsync(hotel.Api, code, "Hopper")).Code);

        // … but the desk's QR and a device verified before are other paths: the lock never touches them.
        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        var session = await ExchangeAsync(hotel.Api, TokenOf(qr));
        Assert.Equal(HttpStatusCode.OK, session.Status);
        Assert.Equal(HttpStatusCode.OK, (await GuestGetAsync(hotel.Api, Jwt(session), "/api/guest/stay")).Status);
        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(hotel.Api, device)).Status);
    }

    [Fact]
    public async Task G4_front_desk_releases_a_rooms_lock_audited_and_only_for_its_own_stays()
    {
        var (hotel, stay, _) = await InHouseAsync(lastName: "Hopper");
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var code = await RotateAsync(hotel, room);
        await LockAsync(hotel, code);
        var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var (otherHotel, _, _) = await InHouseAsync();

        // Housekeeping may not, and another tenant's receptionist cannot even find the stay.
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.DeleteJsonAsync($"/api/stays/{stay}/guest-verification-lock", Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await otherHotel.Desk.DeleteJsonAsync($"/api/stays/{stay}/guest-verification-lock", Token)).Status);
        Assert.Equal("guest.verification_throttled", (await VerifyAsync(hotel.Api, code, "Hopper")).Code);

        var released = await hotel.Desk.DeleteJsonAsync($"/api/stays/{stay}/guest-verification-lock", Token);

        Assert.Equal(HttpStatusCode.NoContent, released.Status);
        Assert.Equal(HttpStatusCode.OK, (await VerifyAsync(hotel.Api, code, "Hopper")).Status);
        var audited = await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString,
            "SELECT after::text FROM audit.audit_logs WHERE tenant_id = @t AND entity_type = 'frontdesk.guest_verification_releases' AND action = 'Created' AND user_id IS NOT NULL",
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value));
        Assert.Contains(room.ToString(), audited, StringComparison.Ordinal);
        Assert.Contains("\"failuresCleared\": 5", audited, StringComparison.Ordinal);

        // Releasing again with nothing to release changes nothing and writes no second entry (idempotent).
        Assert.Equal(HttpStatusCode.NoContent, (await hotel.Desk.DeleteJsonAsync($"/api/stays/{stay}/guest-verification-lock", Token)).Status);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM audit.audit_logs WHERE tenant_id = @t AND entity_type = 'frontdesk.guest_verification_releases'",
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value)));

        // The lock comes back after five new failures: a release forgives the past, it does not switch the limit off.
        await LockAsync(hotel, code);
        Assert.Equal("guest.verification_throttled", (await VerifyAsync(hotel.Api, code, "Hopper")).Code);
    }

    [Fact]
    public async Task Break_brute_force_from_one_ip_hits_the_per_ip_limit()
    {
        await using var api = new ApiFactory(database, settings: new Dictionary<string, string>
        {
            ["RateLimiting:Enabled"] = "true",
            ["RateLimiting:GuestRoomEntriesPerMinute"] = "3",
            ["RateLimiting:GuestSessionsPerMinute"] = "3",
        });
        await api.StartAsync();

        var verifications = new List<HttpStatusCode>();
        var sessions = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            verifications.Add((await VerifyAsync(api, GuestSecret.New(16), "Hopper")).Status);
            sessions.Add((await ExchangeAsync(api, GuestSecret.New(32))).Status);
        }

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], verifications);
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], sessions);
    }

    [Fact]
    public async Task Break_token_of_another_tenant_or_property_grants_nothing()
    {
        var (hotelA, stayA, _) = await InHouseAsync();
        var (hotelB, stayB, _) = await InHouseAsync();
        var tokenA = TokenOf(await hotelA.Desk.PostJsonAsync($"/api/stays/{stayA}/guest-access", new { }, Token));
        var jwtB = Jwt(await ExchangeAsync(hotelB.Api, TokenOf(await hotelB.Desk.PostJsonAsync($"/api/stays/{stayB}/guest-access", new { }, Token))));
        var tokenIdA = await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT id FROM frontdesk.guest_access_tokens WHERE stay_id = @s", Token, ("s", stayA));
        var (tenantA, propertyA) = (hotelA.Hotel.Tenant.TenantId.Value, hotelA.Hotel.Tenant.PropertyId.Value);
        var (tenantB, propertyB) = (hotelB.Hotel.Tenant.TenantId.Value, hotelB.Hotel.Tenant.PropertyId.Value);

        // B's guest presenting A's token while signed in as B: the locator never switches tenants.
        using var asGuestB = hotelB.Api.CreateHttpsClient().WithBearer(jwtB);
        Assert.Equal("guest.access_invalid", (await asGuestB.PostJsonAsync("/api/guest/sessions", new { token = tokenA }, Token)).Code);

        // Correctly signed JWTs pairing A's token and stay with B's tenant, or with another property of A's tenant: RLS and
        // the property check find no such token — nothing of A's stay is answered.
        var forgedTenant = TestTokens.IssueGuest(hotelA.Api, tenantB, propertyB, stayA, tokenIdA);
        var forgedProperty = TestTokens.IssueGuest(hotelA.Api, tenantA, Guid.CreateVersion7(), stayA, tokenIdA);
        Assert.Equal("guest.access_ended", (await GuestGetAsync(hotelA.Api, forgedTenant, "/api/guest/stay")).Code);
        Assert.Equal("guest.access_ended", (await GuestGetAsync(hotelA.Api, forgedProperty, "/api/guest/stay")).Code);

        // The genuine pairing works, so the refusals above are the isolation, not a broken token.
        Assert.Equal(HttpStatusCode.OK, (await GuestGetAsync(hotelA.Api, TestTokens.IssueGuest(hotelA.Api, tenantA, propertyA, stayA, tokenIdA), "/api/guest/stay")).Status);
    }

    [Fact]
    public async Task Break_guest_and_staff_tokens_never_cross_surfaces()
    {
        var (hotel, stay, _) = await InHouseAsync();
        var jwt = Jwt(await ExchangeAsync(hotel.Api, TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token))));
        using var guestOnStaff = hotel.Api.CreateHttpsClient().WithBearer(jwt);
        var staffToken = hotel.Desk.DefaultRequestHeaders.Authorization!.Parameter!;

        // A guest JWT on staff endpoints: wrong audience for the staff scheme → unauthenticated.
        Assert.Equal(HttpStatusCode.Unauthorized, (await guestOnStaff.GetJsonAsync($"/api/stays/{stay}", Token)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guestOnStaff.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guestOnStaff.GetJsonAsync("/api/me/permissions", Token)).Status);

        // A staff JWT on the guest surface: wrong audience for the guest scheme → unauthenticated.
        Assert.Equal(HttpStatusCode.Unauthorized, (await GuestGetAsync(hotel.Api, staffToken, "/api/guest/stay")).Status);
    }

    [Fact]
    public async Task Break_tampered_or_garbage_tokens_are_refused()
    {
        var (hotel, stay, _) = await InHouseAsync();
        var token = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));
        var jwt = Jwt(await ExchangeAsync(hotel.Api, token));

        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, token[..^1] + (token[^1] == 'A' ? 'B' : 'A'))).Code);
        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, string.Empty)).Code);
        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, new string('a', 10_000))).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GuestGetAsync(hotel.Api, jwt[..^2] + "xx", "/api/guest/stay")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GuestGetAsync(hotel.Api, null, "/api/guest/stay")).Status);
    }

    [Fact]
    public async Task G2a_a_new_check_in_qr_revokes_the_previous_one_and_keeps_verified_devices()
    {
        var (hotel, stay, _) = await InHouseAsync(lastName: "Hopper");
        var code = await RotateAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        var device = (await VerifyAsync(hotel.Api, code, "Hopper")).Body.GetProperty("deviceToken").GetString()!;
        var first = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));
        var firstJwt = Jwt(await ExchangeAsync(hotel.Api, first));

        // The desk shows the QR again (the guest did not scan it, or a new phone): the earlier QR stops working at once.
        var second = TokenOf(await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token));

        Assert.Equal("guest.access_invalid", (await ExchangeAsync(hotel.Api, first)).Code);
        Assert.Equal("guest.access_ended", (await GuestGetAsync(hotel.Api, firstJwt, "/api/guest/stay")).Code);
        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(hotel.Api, second)).Status);
        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(hotel.Api, device)).Status); // a verified device is not a QR
        Assert.Equal("Replaced", await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString,
            "SELECT string_agg(revocation_reason, ',') FROM frontdesk.guest_access_tokens WHERE stay_id = @s AND revoked_at IS NOT NULL",
            Token,
            ("s", stay)));
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM frontdesk.guest_access_tokens WHERE stay_id = @s AND channel = 'CheckInQr' AND revoked_at IS NULL",
            Token,
            ("s", stay)));
    }

    // ---------- Helpers ----------

    private async Task<(StayHotel Hotel, Guid Stay, Guid Folio)> InHouseAsync(ApiFactory? api = null, string lastName = "Hopper")
    {
        var hotel = await database.StayHotelAsync(Token, api);
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], 2, cancellationToken: Token, lastName: lastName);
        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.Equal(HttpStatusCode.Created, checkedIn.Status);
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

    private static async Task CheckOutAsync(StayHotel hotel, Guid stay, Guid folio)
    {
        _ = folio; // opened before (check-out needs it); nothing was charged, so the balance is 0
        var response = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.OK, response.Status);
    }

    /// <summary>Five wrong surnames: the room's verification is locked for 15 minutes (G4).</summary>
    private static async Task LockAsync(StayHotel hotel, string code)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal("guest.verification_failed", (await VerifyAsync(hotel.Api, code, $"Guess{attempt}")).Code);
        }
    }

    private static async Task<string> RotateAsync(StayHotel hotel, Guid room)
    {
        var response = await hotel.Manager.PostJsonAsync($"/api/rooms/{room}/qr-code", new { }, Token);
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var url = response.Body.GetProperty("url").GetString()!;
        Assert.Contains("/room#c=", url, StringComparison.Ordinal);
        return Uri.UnescapeDataString(url[(url.IndexOf("#c=", StringComparison.Ordinal) + 3)..]);
    }

    private static string TokenOf(ApiResponse qr)
    {
        Assert.Equal(HttpStatusCode.OK, qr.Status);
        var url = qr.Body.GetProperty("url").GetString()!;
        return Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
    }

    private static string Jwt(ApiResponse session)
    {
        Assert.Equal(HttpStatusCode.OK, session.Status);
        return session.Body.GetProperty("accessToken").GetString()!;
    }

    private static string? ClaimOf(string jwt, string claim) =>
        new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(jwt).Claims.SingleOrDefault(candidate => candidate.Type == claim)?.Value;

    private static Task<ApiResponse> ExchangeAsync(ApiFactory api, string token) => AnonymousPostAsync(api, "/api/guest/sessions", new { token });

    private static Task<ApiResponse> VerifyAsync(ApiFactory api, string code, string lastName) =>
        AnonymousPostAsync(api, "/api/guest/room-entry/verifications", new { roomCode = code, lastName });

    private static async Task<ApiResponse> AnonymousPostAsync(ApiFactory api, string uri, object body)
    {
        using var client = api.CreateHttpsClient();
        return await client.PostJsonAsync(uri, body, Token);
    }

    private static async Task<ApiResponse> GuestGetAsync(ApiFactory api, string? jwt, string uri)
    {
        using var client = api.CreateHttpsClient();
        if (jwt is not null)
        {
            client.WithBearer(jwt);
        }

        return await client.GetJsonAsync(uri, Token);
    }
}
