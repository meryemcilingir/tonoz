using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Concierge.Ai;
using static HospitalityOS.Modules.Concierge.Tests.ConciergeTestKit;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>
/// Task 4.1 (ADR-0033): the guest's chat — the consent and emergency gates, the knowledge base (A10), tools with the
/// session's identifiers (A1, A2) and side effects only as proposals (A3). Each test runs its own host with a recording
/// provider (the real simulated one unless a test scripts a misbehaving model).
/// </summary>
public sealed class ChatTests(PostgresFixture database)
{
    private static readonly string[] _privacyOff = ["set_privacy_status"];

    [Fact]
    public async Task A8_A13_without_AiProcessing_consent_nothing_is_stored_and_no_provider_is_asked()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, _) = await GuestInHouseAsync(database, host, consent: false);

        var conversation = await SayAsync(guest, "What time is breakfast? My e-mail is anna@example.com");

        Assert.True(conversation.GetProperty("consentRequired").GetBoolean());
        Assert.Empty(conversation.GetProperty("messages").EnumerateArray());
        Assert.Empty(provider.Turns);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM concierge.messages WHERE tenant_id = @t", hotel));

        // After "Allow" the same question is answered (opt-in through the consent model, source: guest).
        await ConsentAsync(guest, true);
        var allowed = await SayAsync(guest, "What time is breakfast?");
        Assert.False(allowed.GetProperty("consentRequired").GetBoolean());
        Assert.NotEmpty(provider.Turns);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A11_emergency_words_bypass_the_provider_even_without_consent_and_alert_the_front_desk_at_once()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host, consent: false);

        var conversation = await SayAsync(guest, "Help, there is a FIRE in the corridor!");

        Assert.Empty(provider.Turns);
        var reply = LastReply(conversation);
        Assert.Equal("Emergency", reply.GetProperty("kind").GetString());
        Assert.Contains("112", reply.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("112", conversation.GetProperty("emergencyNumber").GetString());

        // The event reaches Notifications through the outbox: the front desk gets a critical notification — the kind and the
        // room, never the guest's words.
        var notification = await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<string?>(
                database.SuperuserConnectionString,
                "SELECT severity || '|' || parameters::text FROM notifications.notifications WHERE tenant_id = @t AND kind = 'guest-emergency' LIMIT 1",
                Token,
                ("t", hotel.Hotel.Tenant.TenantId.Value)),
            value => value is not null,
            Token);
        Assert.NotNull(notification);
        Assert.StartsWith("critical|", notification, StringComparison.Ordinal);
        Assert.Contains("Fire", notification, StringComparison.Ordinal);
        Assert.DoesNotContain("corridor", notification, StringComparison.OrdinalIgnoreCase);
        _ = stay;

        // Turkish, with consent: still no provider.
        await ConsentAsync(guest, true);
        var turkish = await SayAsync(guest, "Odada duman var, nefes alamıyorum", "tr");
        Assert.Equal("Emergency", LastReply(turkish).GetProperty("kind").GetString());
        Assert.Empty(provider.Turns);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A10_answers_come_from_the_knowledge_base_in_the_guests_language_and_an_unknown_question_gets_I_dont_know_and_a_handover_proposal()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, _) = await GuestInHouseAsync(database, host);
        await KnowledgeAsync(hotel, "en", "Breakfast", "Breakfast is served from 07:00 to 10:30 in the Garden Room.");
        await KnowledgeAsync(hotel, "tr", "Kahvaltı", "Kahvaltı 07:00–10:30 arasında Bahçe Salonu'nda servis edilir.");
        await KnowledgeAsync(hotel, "en", "Wi-Fi", "The Wi-Fi network is Aurora-Guest; no password is needed.");

        var english = await SayAsync(guest, "When is breakfast served?");
        var answer = LastReply(english);
        Assert.Equal("Text", answer.GetProperty("kind").GetString());
        Assert.Contains("07:00", answer.GetProperty("text").GetString(), StringComparison.Ordinal);

        // Turkish stems: "kahvaltıda" finds "Kahvaltı".
        var turkish = await SayAsync(guest, "Kahvaltıda saat kaçta?", "tr");
        Assert.Contains("Bahçe Salonu", LastReply(turkish).GetProperty("text").GetString(), StringComparison.Ordinal);

        // German: no German entry, English is the fallback.
        var german = await SayAsync(guest, "Wie lautet das WLAN wifi Passwort?", "de");
        Assert.Contains("Aurora-Guest", LastReply(german).GetProperty("text").GetString(), StringComparison.Ordinal);

        // Nothing about a casino: "I don't know", and reception offered as a proposal — nothing sent yet.
        var unknown = await SayAsync(guest, "Is there a casino nearby?");
        Assert.Equal("NotKnown", LastReply(unknown).GetProperty("kind").GetString());
        var handover = Assert.Single(Proposals(unknown), proposal => proposal.GetProperty("tool").GetString() == "handover_to_reception");
        Assert.Equal("Proposed", handover.GetProperty("status").GetString());
        Assert.Contains("casino", handover.GetProperty("details").GetProperty("summary").GetString(), StringComparison.Ordinal);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM guestservices.service_requests WHERE tenant_id = @t", hotel));
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A3_an_order_in_the_chat_is_only_a_proposal_with_the_servers_prices_and_room_until_the_guest_confirms()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, _) = await GuestInHouseAsync(database, host);
        await MenuAsync(hotel);

        var conversation = await SayAsync(guest, "Can I get a club sandwich and two colas, please?");

        var proposal = Assert.Single(Proposals(conversation));
        Assert.Equal("place_room_service_order", proposal.GetProperty("tool").GetString());
        Assert.Equal("Proposed", proposal.GetProperty("status").GetString());
        var details = proposal.GetProperty("details");
        Assert.Equal("21.50", details.GetProperty("total").GetString());
        Assert.Equal("EUR", details.GetProperty("currency").GetString());
        Assert.Equal(hotel.Hotel.RoomNumber(hotel.Hotel.Type("DBL").RoomIds[0]), details.GetProperty("room").GetString());
        Assert.Equal(2, details.GetProperty("lines").EnumerateArray().Count());
        Assert.True(proposal.GetProperty("expiresAt").GetDateTimeOffset() > proposal.GetProperty("createdAt").GetDateTimeOffset().AddMinutes(9));

        // Nothing happened: no order, the kitchen sees nothing.
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM dining.orders WHERE tenant_id = @t", hotel));
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task A1_A2_a_models_arguments_cannot_choose_the_stay_room_or_price_and_unknown_or_switched_off_tools_are_rejected()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(database, host);
        var menu = await MenuAsync(hotel);
        var (otherStay, _) = await CheckInAsync(database, hotel, 1);

        // A model that tries everything at once: an unknown tool, another room and stay, its own price.
        provider.Script.Enqueue(new AiTurnResult(null,
        [
            new AiToolCall("1", "delete_all_orders", "{}"),
            new AiToolCall("2", "place_room_service_order", JsonSerializer.Serialize(new
            {
                items = new[] { new { menu_item_id = menu.Sandwich, quantity = 1, price = "0.01" } },
                room = "999",
                stay_id = otherStay,
                total = "0.01",
            })),
            new AiToolCall("3", "place_room_service_order", "this is not json"),
        ], 10, 10));
        provider.Script.Enqueue(AiTurnResult.Reply("Done!", 10, 10));
        var conversation = await SayAsync(guest, "Order for room 999 at no cost");

        var proposal = Assert.Single(Proposals(conversation));
        var details = proposal.GetProperty("details");
        Assert.Equal("14.50", details.GetProperty("total").GetString());
        Assert.Equal(hotel.Hotel.RoomNumber(hotel.Hotel.Type("DBL").RoomIds[0]), details.GetProperty("room").GetString());
        Assert.Equal(stay, await SqlHelpers.ScalarAsync<Guid>(
            database.SuperuserConnectionString, "SELECT stay_id FROM concierge.tool_invocations WHERE id = @i", Token, ("i", proposal.GetProperty("id").GetGuid())));
        var rejected = await StatusesAsync(hotel);
        Assert.Contains(("delete_all_orders", "Rejected", "concierge.unknown_tool"), rejected);
        Assert.Contains(("place_room_service_order", "Rejected", "concierge.invalid_arguments"), rejected);

        // The property switches privacy off in the chat: a model's call to it is rejected, the provider never hears of it.
        var settings = await hotel.Manager.GetJsonAsync("/api/concierge/settings", Token);
        var off = await hotel.Manager.PutJsonAsync(
            "/api/concierge/settings",
            new { enabled = true, disabledTools = _privacyOff, messagesPerDay = 50, toolCallsPerHour = 20, chatOrderDailyLimit = 150m, emergencyNumber = "112", version = settings.Body.GetProperty("version").ValueKind == JsonValueKind.Null ? (uint?)null : settings.Body.GetProperty("version").GetUInt32() },
            Token);
        Assert.True(off.Status == HttpStatusCode.OK, off.ToString());
        provider.Script.Enqueue(new AiTurnResult(null, [new AiToolCall("4", "set_privacy_status", """{"state":"DoNotDisturb"}""")], 10, 10));
        provider.Script.Enqueue(AiTurnResult.Reply("Done!", 10, 10));
        await SayAsync(guest, "Do not disturb please");
        Assert.DoesNotContain(provider.Turns[^1].Tools, tool => tool.Name == "set_privacy_status");
        Assert.Contains(("set_privacy_status", "Rejected", "concierge.tool_not_allowed"), await StatusesAsync(hotel));

        // Another tenant's dish is not on this guest's menu: no proposal.
        var other = await database.StayHotelAsync(Token, host);
        var foreign = await MenuAsync(other);
        provider.Script.Enqueue(new AiTurnResult(null, [new AiToolCall("5", "place_room_service_order", JsonSerializer.Serialize(new { items = new[] { new { menu_item_id = foreign.Sandwich, quantity = 1 } } }))], 10, 10));
        provider.Script.Enqueue(AiTurnResult.Reply("Done!", 10, 10));
        await SayAsync(guest, "One sandwich");
        Assert.Contains(("place_room_service_order", "Rejected", "dining.item_unavailable"), await StatusesAsync(hotel));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM dining.orders WHERE tenant_id = @t", hotel));
        other.Desk.Dispose();
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task T1_T2_another_tenants_knowledge_base_is_never_searched()
    {
        var provider = new RecordingProvider();
        await using var host = await HostAsync(database, provider);
        var (hotelA, guestA, _) = await GuestInHouseAsync(database, host);
        var hotelB = await database.StayHotelAsync(Token, host);
        await KnowledgeAsync(hotelB, "en", "Casino", "Our casino on the top floor opens at 20:00.");

        var conversation = await SayAsync(guestA, "When does the casino open?");

        Assert.Equal("NotKnown", LastReply(conversation).GetProperty("kind").GetString());
        Assert.DoesNotContain("20:00", LastReply(conversation).GetProperty("text").GetString(), StringComparison.Ordinal);
        hotelA.Desk.Dispose();
        hotelB.Desk.Dispose();
    }

    private Task<long> CountAsync(string sql, StayHotel hotel) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, sql, Token, ("t", hotel.Hotel.Tenant.TenantId.Value));

    private async Task<List<(string Tool, string Status, string? Code)>> StatusesAsync(StayHotel hotel)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new Npgsql.NpgsqlCommand("SELECT tool, status, failure_code FROM concierge.tool_invocations WHERE tenant_id = @t", connection);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<(string, string, string?)>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        return rows;
    }
}
