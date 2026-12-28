using System.Net;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.Modules.Insights.Tests;

/// <summary>
/// Task 5.4a: the full Ops Timeline — filters (module, actor, room, a day in the property's time zone) on the server and
/// older pages with <c>beforeSequence</c> through the 90 days kept.
/// </summary>
public sealed class TimelineFilterTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Filters_apply_on_the_server_and_older_pages_reach_back_through_the_retained_entries()
    {
        var hotel = await database.SeedHotelAsync(await database.CreateTenantAsync(Token), Token); // Europe/Istanbul (UTC+3)
        var manager = await database.SignInAsync(hotel.Tenant, "GM", Token);
        var today = TestClock.Now;
        // 1–3: front desk by staff in room 101 today; 4: automation run in room 101 today; 5: system housekeeping yesterday, room 102.
        await InsertAsync(1, "frontdesk", "frontdesk.stay-checked-in", "Staff", "101", today.AddMinutes(-50));
        await InsertAsync(2, "frontdesk", "frontdesk.stay-extended", "Staff", "101", today.AddMinutes(-40));
        await InsertAsync(3, "frontdesk", "frontdesk.stay-checked-out", "Staff", "101", today.AddMinutes(-30));
        await InsertAsync(4, "automation", "automation.rule-executed", "Automation", "101", today.AddMinutes(-20));
        await InsertAsync(5, "housekeeping", "housekeeping.cleaning-task-created", "System", "102", today.AddDays(-1));

        Assert.Equal([4L], await SequencesAsync("module=automation"));
        Assert.Equal([4L], await SequencesAsync("actor=Automation"));
        Assert.Equal([5L], await SequencesAsync("room=102"));
        Assert.Equal([1L, 2L, 3L], await SequencesAsync("module=frontdesk&actor=Staff&room=101"));
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(today.AddMinutes(-20), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        var localYesterday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(today.AddDays(-1), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        Assert.Contains(5L, await SequencesAsync($"date={localYesterday:yyyy-MM-dd}"));
        Assert.DoesNotContain(5L, await SequencesAsync($"date={localToday:yyyy-MM-dd}"));

        // Older pages: the latest two, then the two before, then the last one without more.
        var first = await manager.GetJsonAsync("/api/insights/timeline?limit=2", Token);
        Assert.Equal([4L, 5L], first.Body.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64()));
        Assert.True(first.Body.GetProperty("hasOlder").GetBoolean());
        var second = await manager.GetJsonAsync("/api/insights/timeline?limit=2&beforeSequence=4", Token);
        Assert.Equal([2L, 3L], second.Body.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64()));
        var third = await manager.GetJsonAsync("/api/insights/timeline?limit=2&beforeSequence=2", Token);
        Assert.Equal([1L], third.Body.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64()));
        Assert.False(third.Body.GetProperty("hasOlder").GetBoolean());

        // Filtered older pages; with both cursors the catch-up (afterSequence) wins.
        var olderStaff = await manager.GetJsonAsync("/api/insights/timeline?limit=1&beforeSequence=3&actor=Staff", Token);
        Assert.Equal([2L], olderStaff.Body.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64()));
        var both = await manager.GetJsonAsync("/api/insights/timeline?afterSequence=3&beforeSequence=2", Token);
        Assert.Equal([4L, 5L], both.Body.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64()));

        async Task<IReadOnlyList<long>> SequencesAsync(string query)
        {
            var response = await manager.GetJsonAsync($"/api/insights/timeline?{query}", Token);
            Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
            return [.. response.Body.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64())];
        }

        async Task InsertAsync(long sequence, string module, string type, string actor, string room, DateTimeOffset at)
        {
            await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
            await connection.OpenAsync(Token);
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO insights.timeline_entries (tenant_id, property_id, sequence, event_id, type, module, summary_key, summary_args, actor_type, actor_id,
                    room_id, room_number, occurred_at, correlation_id, payload)
                VALUES (@tenant, @property, @sequence, @event, @type, @module, 'timeline.' || @type, '{}', @actor, NULL, NULL, @room, @at, NULL, '{}')
                """,
                connection);
            command.Parameters.AddWithValue("tenant", hotel.Tenant.TenantId.Value);
            command.Parameters.AddWithValue("property", hotel.Tenant.PropertyId.Value);
            command.Parameters.AddWithValue("sequence", sequence);
            command.Parameters.AddWithValue("event", Guid.CreateVersion7());
            command.Parameters.AddWithValue("type", type);
            command.Parameters.AddWithValue("module", module);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("room", room);
            command.Parameters.AddWithValue("at", at);
            await command.ExecuteNonQueryAsync(Token);
        }
    }
}
