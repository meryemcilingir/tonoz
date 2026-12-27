using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using static HospitalityOS.Modules.Concierge.Tests.ConciergeTestKit;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>
/// Task 4.2 (A3, A4, ADR-0033): a proposal acts only through the guest's Confirm — once, under the invocation's
/// idempotency key, within 10 minutes, for the session's own stay; "yes" in the chat never acts.
/// </summary>
public sealed class ConfirmationTests(PostgresFixture database)
{
    [Fact]
    public async Task A3_A4_confirming_an_order_places_it_once_even_when_the_guest_taps_four_times_at_once_and_replays_the_key()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host);
        await MenuAsync(hotel);
        var proposal = Assert.Single(Proposals(await SayAsync(guest, "Can I get a club sandwich and two colas, please?")));
        var id = proposal.GetProperty("id").GetGuid();

        // Typing "yes" is only a message: nothing is ordered.
        var yes = await SayAsync(guest, "yes");
        Assert.Equal("Text", LastReply(yes).GetProperty("kind").GetString());
        Assert.Equal(0L, await OrdersAsync(hotel));

        // Four taps at the same moment, each with its own key, and a replay of the first key.
        var taps = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ConfirmAsync(guest, id, Guid.NewGuid().ToString("N"))));
        Assert.All(taps, tap => Assert.True(tap.Status is HttpStatusCode.OK or HttpStatusCode.Conflict, tap.ToString()));
        var key = Guid.NewGuid().ToString("N");
        var first = await ConfirmAsync(guest, id, key);
        var replay = await ConfirmAsync(guest, id, key);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(HttpStatusCode.OK, replay.Status);

        Assert.Equal(1L, await OrdersAsync(hotel));
        Assert.Equal("Concierge", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT channel FROM dining.orders WHERE stay_id = @s", Token, ("s", stay)));
        Assert.Equal(21.50m, await SqlHelpers.ScalarAsync<decimal>(database.SuperuserConnectionString, "SELECT total_amount FROM dining.orders WHERE stay_id = @s", Token, ("s", stay)));
        var executed = Proposals(replay.Body).Single(item => item.GetProperty("id").GetGuid() == id);
        Assert.Equal("Executed", executed.GetProperty("status").GetString());
        Assert.Equal(executed.GetProperty("result").GetProperty("orderId").GetGuid(), await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT id FROM dining.orders WHERE stay_id = @s", Token, ("s", stay)));

        // One outcome message, with the server's total and the outlet's accept time.
        var outcomes = replay.Body.GetProperty("messages").EnumerateArray().Where(message => message.GetProperty("text").GetString()!.Contains("21.50 EUR", StringComparison.Ordinal)).ToList();
        Assert.Single(outcomes);
        Assert.Contains("15 minutes", outcomes[0].GetProperty("text").GetString(), StringComparison.Ordinal);

        // A4: the order's idempotency record carries the invocation's key.
        var conversation = await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT conversation_id FROM concierge.tool_invocations WHERE id = @i", Token, ("i", id));
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString, "SELECT count(*) FROM idempotency.idempotency_records WHERE key = @k", Token, ("k", $"concierge:{conversation:N}:{id:N}")));
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A3_an_expired_or_cancelled_proposal_never_acts_and_another_stays_guest_cannot_confirm_it()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, _) = await GuestInHouseAsync(database, host);
        await MenuAsync(hotel);
        var (_, neighbour) = await CheckInAsync(database, hotel, 1);
        await ConsentAsync(neighbour, true);

        var expired = Assert.Single(Proposals(await SayAsync(guest, "I'd like a club sandwich")));
        var expiredId = expired.GetProperty("id").GetGuid();
        await using (var connection = new Npgsql.NpgsqlConnection(database.SuperuserConnectionString))
        {
            await connection.OpenAsync(Token);
            // The API runs on the fixed test clock: the proposal "was made" eleven minutes before it.
            await using var command = new Npgsql.NpgsqlCommand("UPDATE concierge.tool_invocations SET expires_at = created_at - interval '1 minute' WHERE id = @i", connection);
            command.Parameters.AddWithValue("i", expiredId);
            await command.ExecuteNonQueryAsync(Token);
        }

        Assert.Equal("Expired", Proposals(await ViewAsync(guest)).Single(item => item.GetProperty("id").GetGuid() == expiredId).GetProperty("status").GetString());
        var late = await ConfirmAsync(guest, expiredId, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, late.Status);
        Assert.Equal("concierge.proposal_expired", late.Body.GetProperty("code").GetString());

        var cancelled = Proposals(await SayAsync(guest, "I'd like a club sandwich")).Single(item => item.GetProperty("status").GetString() == "Proposed");
        var cancelledId = cancelled.GetProperty("id").GetGuid();

        // The neighbour (another stay of the same hotel) cannot confirm or cancel this guest's proposal.
        Assert.Equal(HttpStatusCode.NotFound, (await ConfirmAsync(neighbour, cancelledId, Guid.NewGuid().ToString("N"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await neighbour.PostJsonAsync($"/api/guest/concierge/tool-invocations/{cancelledId}/cancellation", new { }, Token)).Status);

        Assert.Equal(HttpStatusCode.OK, (await guest.PostJsonAsync($"/api/guest/concierge/tool-invocations/{cancelledId}/cancellation", new { }, Token)).Status);
        var afterCancel = await ConfirmAsync(guest, cancelledId, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, afterCancel.Status);
        Assert.Equal("concierge.proposal_closed", afterCancel.Body.GetProperty("code").GetString());

        // Without a key the confirmation is refused (E5).
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostJsonAsync($"/api/guest/concierge/tool-invocations/{cancelledId}/confirmation", new { }, Token)).Status);
        Assert.Equal(0L, await OrdersAsync(hotel));
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A3_requests_privacy_late_check_out_and_the_handover_act_only_after_confirmation_and_reception_is_told()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host);

        var towels = Assert.Single(Proposals(await SayAsync(guest, "Two more towels please")));
        var dnd = Proposals(await SayAsync(guest, "Please do not disturb")).Single(item => item.GetProperty("tool").GetString() == "set_privacy_status");
        var late = Proposals(await SayAsync(guest, "Could we have a late check-out at 13:00?")).Single(item => item.GetProperty("tool").GetString() == "request_late_checkout");
        var handover = Proposals(await SayAsync(guest, "I want to talk to reception")).Single(item => item.GetProperty("tool").GetString() == "handover_to_reception");

        // Proposed only: nothing in GuestServices yet.
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.service_requests WHERE stay_id = @s", Token, ("s", stay)));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.room_privacy WHERE state = 'DoNotDisturb' AND tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)));

        foreach (var proposal in new[] { towels, dnd, late, handover })
        {
            var confirmed = await ConfirmAsync(guest, proposal.GetProperty("id").GetGuid(), Guid.NewGuid().ToString("N"));
            Assert.True(confirmed.Status == HttpStatusCode.OK, confirmed.ToString());
            Assert.Equal("Executed", Proposals(confirmed.Body).Single(item => item.GetProperty("id").GetGuid() == proposal.GetProperty("id").GetGuid()).GetProperty("status").GetString());
        }

        var categories = await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString, "SELECT string_agg(category || ':' || channel || ':' || department, ',' ORDER BY category) FROM guestservices.service_requests WHERE stay_id = @s", Token, ("s", stay));
        Assert.Equal("LateCheckOut:Concierge:FrontOffice,Reception:Concierge:FrontOffice,Towels:Concierge:Housekeeping", categories);
        Assert.Contains("13:00", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT description FROM guestservices.service_requests WHERE stay_id = @s AND category = 'LateCheckOut'", Token, ("s", stay)), StringComparison.Ordinal);
        Assert.Contains("talk to reception", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT description FROM guestservices.service_requests WHERE stay_id = @s AND category = 'Reception'", Token, ("s", stay)), StringComparison.Ordinal);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.room_privacy WHERE state = 'DoNotDisturb' AND tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)));

        // Reception hears of the handover and the late check-out (shared host's outbox → Notifications).
        foreach (var kind in new[] { "concierge-handover", "late-check-out-request" })
        {
            var count = await Eventually.UntilAsync(
                () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = @k", Token, ("t", hotel.Hotel.Tenant.TenantId.Value), ("k", kind)),
                value => value > 0,
                Token);
            Assert.True(count > 0, kind);
        }

        hotel.Desk.Dispose();
    }

    private static Task<ApiResponse> ConfirmAsync(HttpClient guest, Guid id, string key) =>
        guest.PostJsonAsync($"/api/guest/concierge/tool-invocations/{id}/confirmation", new { }, Token, key);

    private static async Task<JsonElement> ViewAsync(HttpClient guest)
    {
        var view = await guest.GetJsonAsync("/api/guest/concierge", Token);
        Assert.True(view.Status == HttpStatusCode.OK, view.ToString());
        return view.Body;
    }

    private Task<long> OrdersAsync(StayHotel hotel) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM dining.orders WHERE tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value));
}
