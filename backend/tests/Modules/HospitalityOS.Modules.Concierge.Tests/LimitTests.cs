using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Concierge.Features;
using Microsoft.Extensions.DependencyInjection;
using static HospitalityOS.Modules.Concierge.Tests.ConciergeTestKit;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>
/// Task 4.3 (A5, A6, A12; owner 2026-12-27): the per-property limits, chat orders above the daily amount waiting for
/// reception, the guest's personal data never reaching the provider, 30-day retention and the guest's erasure.
/// </summary>
public sealed class LimitTests(PostgresFixture database)
{
    [Fact]
    public async Task A5_messages_per_day_tool_calls_per_hour_and_the_tenants_tokens_answer_contact_reception_without_asking_the_provider()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider, new() { ["Ai:Limits:TenantDailyTokens"] = "100000" });
        var (hotel, guest, _) = await GuestInHouseAsync(database, host);
        await SettingsAsync(hotel, messagesPerDay: 2, toolCallsPerHour: 20);

        await SayAsync(guest, "Hello");
        await SayAsync(guest, "When is breakfast?");
        var asked = provider.Turns.Count;
        var third = await SayAsync(guest, "And the pool?");
        Assert.Equal("LimitReached", LastReply(third).GetProperty("kind").GetString());
        Assert.Contains("reception", LastReply(third).GetProperty("text").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(asked, provider.Turns.Count);

        // One tool call an hour: the second question that needs a tool is refused.
        var (_, other) = await CheckInAsync(database, hotel, 1);
        await ConsentAsync(other, true);
        await SettingsAsync(hotel, messagesPerDay: 50, toolCallsPerHour: 1);
        await SayAsync(other, "When is breakfast?");
        var refused = await SayAsync(other, "What time does the pool open?");
        Assert.Equal("LimitReached", LastReply(refused).GetProperty("kind").GetString());
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A5_the_tenants_daily_token_cap_stops_the_chat_for_every_stay()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider, new() { ["Ai:Limits:TenantDailyTokens"] = "1" });
        var (hotel, guest, _) = await GuestInHouseAsync(database, host);

        await SayAsync(guest, "When is breakfast?");
        var asked = provider.Turns.Count;
        var capped = await SayAsync(guest, "And the pool?");

        Assert.Equal("LimitReached", LastReply(capped).GetProperty("kind").GetString());
        Assert.Equal(asked, provider.Turns.Count);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A5_a_chat_order_above_the_daily_amount_waits_for_reception_who_approves_or_declines_it_and_nothing_is_ordered_before()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host);
        await MenuAsync(hotel);
        await SettingsAsync(hotel, chatOrderDailyLimit: 20m);

        // 21.50 EUR > 20: confirmed by the guest, but reception decides.
        var first = Assert.Single(Proposals(await SayAsync(guest, "Can I get a club sandwich and two colas, please?")));
        var waiting = await ConfirmAsync(guest, first.GetProperty("id").GetGuid());
        Assert.Equal("AwaitingReception", Proposal(waiting, first).GetProperty("status").GetString());
        Assert.Contains("reception will confirm", LastReply(waiting).GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(0L, await OrdersAsync(stay));

        // Reception sees it (folio.post-charge) and is notified.
        var list = await hotel.Desk.GetJsonAsync("/api/concierge/approvals", Token);
        Assert.True(list.Status == HttpStatusCode.OK, list.ToString());
        var item = Assert.Single(list.Body.EnumerateArray());
        Assert.Equal("21.50", item.GetProperty("details").GetProperty("total").GetString());
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = 'concierge-order-approval'", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count > 0,
            Token);

        // A housekeeper may not approve (no folio.post-charge).
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token, api: hotel.Api);
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.PostJsonAsync($"/api/concierge/approvals/{item.GetProperty("id").GetGuid()}/approval", new { }, Token, Guid.NewGuid().ToString("N"))).Status);

        var approved = await hotel.Desk.PostJsonAsync($"/api/concierge/approvals/{item.GetProperty("id").GetGuid()}/approval", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(approved.Status is HttpStatusCode.OK or HttpStatusCode.NoContent, approved.ToString());
        Assert.Equal(1L, await OrdersAsync(stay));
        Assert.Contains("21.50 EUR", LastReply(await ViewAsync(guest)).GetProperty("text").GetString(), StringComparison.Ordinal);

        // The day's chat orders are already 21.50: the next one waits too; declined, nothing is ordered.
        var second = Proposals(await SayAsync(guest, "I'd like a club sandwich")).Single(proposal => proposal.GetProperty("status").GetString() == "Proposed");
        Assert.Equal("AwaitingReception", Proposal(await ConfirmAsync(guest, second.GetProperty("id").GetGuid()), second).GetProperty("status").GetString());
        var declined = await hotel.Desk.PostJsonAsync($"/api/concierge/approvals/{second.GetProperty("id").GetGuid()}/rejection", new { }, Token);
        Assert.True(declined.Status is HttpStatusCode.OK or HttpStatusCode.NoContent, declined.ToString());
        var after = await ViewAsync(guest);
        Assert.Equal("Cancelled", Proposal(after, second).GetProperty("status").GetString());
        Assert.Contains("could not accept", LastReply(after).GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(1L, await OrdersAsync(stay));
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A6_the_guests_name_contact_data_and_bank_details_never_reach_the_provider_but_staff_read_the_guests_words()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host);

        // The booker of the test hotel is Grace Hopper.
        var conversation = await SayAsync(guest, "Hi, this is GRACE hopper, two towels please; mail grace.h@example.org or +49 30 1234567, IBAN DE89 3704 0044 0532 0130 00");

        var sent = string.Join("\n", provider.Turns.SelectMany(turn => turn.Messages).Select(message => message.Text));
        foreach (var secret in new[] { "Grace", "GRACE", "hopper", "Hopper", "grace.h@example.org", "1234567", "DE89", "0130 00" })
        {
            Assert.DoesNotContain(secret, sent, StringComparison.Ordinal);
        }

        Assert.Contains("[NAME_", sent, StringComparison.Ordinal);
        Assert.Contains("[IBAN_1]", sent, StringComparison.Ordinal);

        // The card and, after the guest's confirmation, the request hold the guest's own words.
        var towels = Proposals(conversation).Single(proposal => proposal.GetProperty("tool").GetString() == "create_service_request");
        Assert.Contains("grace.h@example.org", towels.GetProperty("details").GetProperty("description").GetString(), StringComparison.Ordinal);
        await ConfirmAsync(guest, towels.GetProperty("id").GetGuid());
        Assert.Contains("GRACE hopper", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT description FROM guestservices.service_requests WHERE stay_id = @s", Token, ("s", stay)), StringComparison.Ordinal);

        // The manager log keeps the redacted text only.
        var redacted = await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT redacted_text FROM concierge.messages WHERE role = 'Guest' AND tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value));
        Assert.DoesNotContain("grace.h@example.org", redacted, StringComparison.Ordinal);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A12_chats_are_deleted_after_30_days_and_at_once_with_the_guests_erasure()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host);
        await SayAsync(guest, "When is breakfast?");
        await SayAsync(guest, "Two towels please");
        var conversation = await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT id FROM concierge.conversations WHERE stay_id = @s", Token, ("s", stay));

        // Day 30 is kept, day 31 goes: one message is made 31 days old, the job runs as the scheduler would.
        await ExecuteAsync("UPDATE concierge.messages SET created_at = created_at - interval '31 days' WHERE id = (SELECT id FROM concierge.messages WHERE conversation_id = @c ORDER BY created_at, id LIMIT 1)", conversation);
        var before = await MessagesAsync(conversation);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new PruneChats(), Token)).IsSuccess);
        }

        Assert.Equal(before - 1, await MessagesAsync(conversation));

        // The guest's erasure: messages, invocations and the conversation are gone.
        var guestId = await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT guest_id FROM guests.stay_history WHERE stay_id = @s LIMIT 1", Token, ("s", stay));
        var erased = await hotel.Manager.PostJsonAsync($"/api/guests/{guestId}/erasure", new { }, Token);
        Assert.True(erased.Status is HttpStatusCode.OK or HttpStatusCode.NoContent, erased.ToString());
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM concierge.conversations WHERE id = @c", Token, ("c", conversation)),
            count => count == 0,
            Token);
        Assert.Equal(0L, await MessagesAsync(conversation));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM concierge.tool_invocations WHERE conversation_id = @c", Token, ("c", conversation)));
        hotel.Desk.Dispose();
    }

    private static async Task SettingsAsync(StayHotel hotel, int messagesPerDay = 50, int toolCallsPerHour = 20, decimal chatOrderDailyLimit = 150m)
    {
        var current = await hotel.Manager.GetJsonAsync("/api/concierge/settings", Token);
        var version = current.Body.GetProperty("version");
        var saved = await hotel.Manager.PutJsonAsync(
            "/api/concierge/settings",
            new { enabled = true, disabledTools = Array.Empty<string>(), messagesPerDay, toolCallsPerHour, chatOrderDailyLimit, emergencyNumber = "112", version = version.ValueKind == JsonValueKind.Null ? (uint?)null : version.GetUInt32() },
            Token);
        Assert.True(saved.Status == HttpStatusCode.OK, saved.ToString());
    }

    private static async Task<JsonElement> ConfirmAsync(HttpClient guest, Guid id)
    {
        var confirmed = await guest.PostJsonAsync($"/api/guest/concierge/tool-invocations/{id}/confirmation", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(confirmed.Status == HttpStatusCode.OK, confirmed.ToString());
        return confirmed.Body;
    }

    private static async Task<JsonElement> ViewAsync(HttpClient guest) => (await guest.GetJsonAsync("/api/guest/concierge", Token)).Body;

    private static JsonElement Proposal(JsonElement conversation, JsonElement proposal) =>
        Proposals(conversation).Single(item => item.GetProperty("id").GetGuid() == proposal.GetProperty("id").GetGuid());

    private Task<long> OrdersAsync(Guid stay) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM dining.orders WHERE stay_id = @s", Token, ("s", stay));

    private Task<long> MessagesAsync(Guid conversation) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM concierge.messages WHERE conversation_id = @c", Token, ("c", conversation));

    private async Task ExecuteAsync(string sql, Guid conversation)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("c", conversation);
        await command.ExecuteNonQueryAsync(Token);
    }
}
