using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.Modules.Insights.Tests;

/// <summary>Task 2.6: the Ops Timeline — entries for TL events with their own sequence, catch-up, live feed, retention.</summary>
public sealed class TimelineTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TL_events_become_entries_with_summary_key_arguments_room_and_actor()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var booking = await hotel.ArrivalAsync(room, cancellationToken: Token);
        await hotel.CheckInAsync(booking, cancellationToken: Token);

        var timeline = await Eventually.UntilAsync(() => TimelineAsync(hotel.Desk, null), body => Types(body).Contains("frontdesk.stay-checked-in"), Token);
        var entries = Entries(timeline);
        var checkedIn = entries.Single(entry => entry.GetProperty("type").GetString() == "frontdesk.stay-checked-in");
        var created = entries.Single(entry => entry.GetProperty("type").GetString() == "reservations.reservation-created");

        Assert.Contains("reservations.room-assigned", Types(timeline));
        Assert.Equal("timeline.frontdesk.stay-checked-in", checkedIn.GetProperty("summaryKey").GetString());
        Assert.Equal("frontdesk", checkedIn.GetProperty("module").GetString());
        Assert.Equal("101", checkedIn.GetProperty("roomNumber").GetString());
        Assert.Equal("101", checkedIn.GetProperty("summaryArgs").GetProperty("room").GetString());
        Assert.Equal("true", checkedIn.GetProperty("summaryArgs").GetProperty("vip").GetString());
        Assert.Equal("Staff", checkedIn.GetProperty("actorType").GetString());
        Assert.Equal(UserIdOf(hotel.Desk), checkedIn.GetProperty("actorId").GetGuid());
        Assert.Equal(room, checkedIn.GetProperty("payload").GetProperty("roomId").GetGuid());
        Assert.False(checkedIn.GetProperty("payload").TryGetProperty("guestIds", out _)); // allow-list, no guest identifiers
        Assert.False(created.GetProperty("payload").TryGetProperty("guestId", out _));
        Assert.Equal(8, created.GetProperty("summaryArgs").GetProperty("confirmationNo").GetString()!.Length);
        var sequences = entries.Select(entry => entry.GetProperty("sequence").GetInt64()).ToList();
        Assert.Equal(sequences.Order(), sequences); // oldest first
        Assert.Equal(sequences.Count, sequences.Distinct().Count());
        Assert.Equal(sequences[^1], timeline.GetProperty("latestSequence").GetInt64());
        Assert.DoesNotContain("frontdesk.room-occupancy-changed", Types(timeline)); // not a TL event
    }

    [Fact]
    public async Task Catch_up_returns_only_later_entries_and_asks_for_a_reset_when_too_far_behind()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);
        var first = await Eventually.UntilAsync(() => TimelineAsync(hotel.Desk, null), body => Entries(body).Count == 1, Token);
        var mark = first.GetProperty("latestSequence").GetInt64();

        var booking = await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);
        await hotel.AssignAsync(booking, rooms[0], Token);
        var caughtUp = await Eventually.UntilAsync(() => TimelineAsync(hotel.Desk, $"afterSequence={mark}"), body => Entries(body).Count == 2, Token);
        var tooFar = await TimelineAsync(hotel.Desk, "afterSequence=0&limit=2");
        var current = await TimelineAsync(hotel.Desk, $"afterSequence={caughtUp.GetProperty("latestSequence").GetInt64()}");

        Assert.True(Types(caughtUp).SequenceEqual(["reservations.reservation-created", "reservations.room-assigned"]), caughtUp.ToString());
        Assert.All(Entries(caughtUp), entry => Assert.True(entry.GetProperty("sequence").GetInt64() > mark));
        Assert.False(caughtUp.GetProperty("resetRequired").GetBoolean());
        Assert.True(tooFar.GetProperty("resetRequired").GetBoolean()); // 3 entries after 0, limit 2
        Assert.Equal(2, Entries(tooFar).Count);
        Assert.Empty(Entries(current));
        Assert.False(current.GetProperty("resetRequired").GetBoolean());
    }

    [Fact]
    public async Task Live_feed_reaches_timeline_viewers_only()
    {
        var hotel = await database.StayHotelAsync(Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token); // no timeline.view
        var viewerMessages = new ConcurrentQueue<JsonElement>();
        var housekeeperMessages = new ConcurrentQueue<JsonElement>();
        await using var viewer = Connect(hotel.Desk);
        await using var other = Connect(housekeeper);
        viewer.On<JsonElement>("message", envelope => viewerMessages.Enqueue(envelope.Clone()));
        other.On<JsonElement>("message", envelope => housekeeperMessages.Enqueue(envelope.Clone()));
        await viewer.StartAsync(Token);
        await other.StartAsync(Token);

        await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);
        var entry = await Eventually.UntilAsync(
            () => Task.FromResult(viewerMessages.FirstOrDefault(message => message.GetProperty("type").GetString() == "insights.timeline-entry-added")),
            message => message.ValueKind == JsonValueKind.Object,
            Token);
        var latest = (await TimelineAsync(hotel.Desk, null)).GetProperty("latestSequence").GetInt64();

        Assert.Equal("reservations.reservation-created", entry.GetProperty("data").GetProperty("type").GetString());
        Assert.Equal(latest, entry.GetProperty("sequence").GetInt64());
        Assert.DoesNotContain(housekeeperMessages, message => message.GetProperty("type").GetString() == "insights.timeline-entry-added");
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.GetJsonAsync("/api/insights/timeline", Token)).Status);
    }

    [Fact]
    public async Task An_event_appears_once_and_entries_older_than_90_days_are_pruned_by_the_daily_job()
    {
        var hotel = await database.StayHotelAsync(Token);
        await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);
        var timeline = await Eventually.UntilAsync(() => TimelineAsync(hotel.Desk, null), body => Entries(body).Count == 1, Token);
        var eventId = Entries(timeline)[0].GetProperty("eventId").GetGuid();

        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(hotel, 9_000, eventId, TestClock.Now));
        await InsertAsync(hotel, 9_001, Guid.NewGuid(), TestClock.Now.AddDays(-91));
        await InsertAsync(hotel, 9_002, Guid.NewGuid(), TestClock.Now.AddDays(-89));
        var failures = await database.Api.Services.GetRequiredService<PropertyJobRunner>().RunAsync(Token);
        var remaining = await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString, "SELECT count(*) FROM insights.timeline_entries WHERE tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        Assert.Equal(0, failures["insights.timeline-retention"]);
        Assert.Equal(2L, remaining); // the booking and the 89-day-old entry
    }

    [Fact]
    public async Task The_platform_role_reads_only_tenant_and_property_of_timeline_entries()
    {
        await using var connection = new NpgsqlConnection(database.PlatformConnectionString);
        await connection.OpenAsync(Token);

        await connection.ExecuteAsync("SELECT tenant_id, property_id FROM insights.timeline_entries LIMIT 1", null, Token);
        var payload = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync("SELECT payload FROM insights.timeline_entries LIMIT 1", null, Token));
        var delete = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync("DELETE FROM insights.timeline_entries", null, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, payload.SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, delete.SqlState);
    }

    private HubConnection Connect(HttpClient client) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(database.Api.Server.BaseAddress, "/hubs/ops"), options =>
            {
                options.HttpMessageHandlerFactory = _ => database.Api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(client.DefaultRequestHeaders.Authorization!.Parameter);
            })
            .Build();

    private async Task InsertAsync(StayHotel hotel, long sequence, Guid eventId, DateTimeOffset occurredAt)
    {
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO insights.timeline_entries (tenant_id, property_id, sequence, event_id, type, module, summary_key, summary_args, actor_type, occurred_at, payload)
            VALUES (@t, @p, @s, @e, 'test.raw', 'test', 'timeline.test.raw', '{}', 'System', @at, '{}')
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("s", sequence);
        command.Parameters.AddWithValue("e", eventId);
        command.Parameters.AddWithValue("at", occurredAt);
        await command.ExecuteNonQueryAsync(Token);
        await transaction.CommitAsync(Token);
    }

    private static async Task<JsonElement> TimelineAsync(HttpClient client, string? query)
    {
        var response = await client.GetJsonAsync("/api/insights/timeline" + (query is null ? string.Empty : "?" + query), Token);
        Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
        return response.Body;
    }

    private static List<JsonElement> Entries(JsonElement timeline) => [.. timeline.GetProperty("entries").EnumerateArray()];

    private static List<string?> Types(JsonElement timeline) => [.. Entries(timeline).Select(entry => entry.GetProperty("type").GetString())];

    private static Guid UserIdOf(HttpClient client)
    {
        var payload = client.DefaultRequestHeaders.Authorization!.Parameter!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return Guid.Parse(json.RootElement.GetProperty("sub").GetString()!);
    }
}
