using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.Modules.Maintenance.Tests;

/// <summary>Task 2.3: work orders, OOO/OOS periods, M1–M5 with conflicts, and FrontDesk's check-in block (M4).</summary>
public sealed class MaintenanceTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task M1_out_of_order_reduces_inventory_for_its_nights_and_M5_an_early_return_gives_back_the_rest()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);

        var period = await StartAsync(supervisor, room, "OutOfOrder", hotel.Today, hotel.Today.AddDays(3));
        var reduced = await Eventually.UntilAsync(() => OutOfOrderAsync(hotel, hotel.Today.AddDays(-1), 5), counts => counts.Sum() == 3, Token);
        await AuditAsync(hotel);
        // The copy starts with the first business day (business-day-started); wait until the audit moved it.
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.business_dates WHERE property_id = @p AND date = @d", Token, ("p", hotel.Hotel.Tenant.PropertyId.Value), ("d", hotel.Today.AddDays(1))),
            count => count == 1,
            Token);
        var returned = await supervisor.PostJsonAsync($"/api/maintenance/periods/{Id(period.Body)}/return-to-service", new { }, Token);
        var after = await Eventually.UntilAsync(() => OutOfOrderAsync(hotel, hotel.Today.AddDays(-1), 5), counts => counts.Sum() == 1, Token);

        Assert.Equal(HttpStatusCode.Created, period.Status);
        Assert.Equal([0, 1, 1, 1, 0], reduced);
        Assert.Equal(HttpStatusCode.OK, returned.Status);
        Assert.Equal(Iso(hotel.Today.AddDays(1)), returned.Body.GetProperty("to").GetString());
        Assert.Equal([0, 1, 0, 0, 0], after); // the night already passed stays out of order
        var events = await database.EventsAsync("maintenance", "maintenance.room-operational-status-changed", hotel.Hotel.Tenant.TenantId, Token);
        Assert.Equal(["OutOfOrder", "InService"], events.Select(item => item.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task M7_deactivating_a_room_keeps_its_open_work_orders_and_marks_the_room_inactive()
    {
        // ADR-0021 (owner, 2026-12-23): the physical repair may still be needed, so the work order is not cancelled.
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        var reported = await hotel.Desk.PostJsonAsync("/api/work-orders", new { roomId = room, category = "Plumbing", priority = "Normal", description = "Leaking pipe" }, Token, Key());
        Assert.Equal(HttpStatusCode.Created, reported.Status);
        Assert.False(reported.Body.GetProperty("roomInactive").GetBoolean());

        var deactivated = await hotel.Manager.DeleteJsonAsync($"/api/rooms/{room}", Token);
        var order = await supervisor.GetJsonAsync($"/api/work-orders/{Id(reported.Body)}", Token);
        var list = await supervisor.GetJsonAsync("/api/work-orders", Token);

        Assert.Equal(HttpStatusCode.NoContent, deactivated.Status);
        Assert.Equal("Open", order.Body.GetProperty("status").GetString());
        Assert.True(order.Body.GetProperty("roomInactive").GetBoolean());
        var listed = Assert.Single(list.Body.EnumerateArray(), entry => Id(entry) == Id(reported.Body));
        Assert.True(listed.GetProperty("roomInactive").GetBoolean());
        Assert.Equal(hotel.Hotel.RoomNumber(room), listed.GetProperty("roomNumber").GetString());
    }

    [Fact]
    public async Task M1_M2_out_of_order_over_sold_nights_raises_a_critical_conflict_and_flags_the_assignment()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var tomorrow = hotel.Today.AddDays(1);
        var flagged = await hotel.BookAsync(tomorrow, 2, cancellationToken: Token);
        await hotel.AssignAsync(flagged, rooms[0], Token);
        await hotel.BookAsync(tomorrow, 2, cancellationToken: Token);
        await hotel.BookAsync(tomorrow, 2, cancellationToken: Token); // DBL sold out (3 of 3)
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);

        await StartAsync(supervisor, rooms[0], "OutOfOrder", tomorrow, tomorrow.AddDays(3), "AC broken");
        var conflict = await ConflictAsync(hotel);
        var reservation = await hotel.ReservationAsync(flagged.ReservationId, Token);
        await hotel.Desk.PutJsonAsync($"/api/reservations/{flagged.ReservationId}/lines/{flagged.LineId}/room", new { roomId = rooms[1], allowTypeChange = false }, Token);
        var reassigned = await hotel.ReservationAsync(flagged.ReservationId, Token);

        Assert.Equal("RoomOutOfOrder", conflict.GetProperty("reason").GetString());
        Assert.Equal(rooms[0], conflict.GetProperty("roomId").GetGuid());
        Assert.Equal(flagged.ReservationId, Assert.Single(conflict.GetProperty("affectedReservationIds").EnumerateArray()).GetGuid());
        Assert.Equal([Iso(tomorrow), Iso(tomorrow.AddDays(1))], conflict.GetProperty("dates").EnumerateArray().Select(date => date.GetString()));
        Assert.Equal("OutOfOrder", Segment(reservation).GetProperty("blockedBy").GetString()); // flagged, not reassigned (M2)
        Assert.Equal(rooms[0], Segment(reservation).GetProperty("roomId").GetGuid());
        Assert.Equal(JsonValueKind.Null, Segment(reassigned).GetProperty("blockedBy").ValueKind);
    }

    [Fact]
    public async Task M2_M3_out_of_service_is_a_warning_conflict_keeps_inventory_and_blocks_new_assignments()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var tomorrow = hotel.Today.AddDays(1);
        var assigned = await hotel.BookAsync(tomorrow, 1, cancellationToken: Token);
        await hotel.AssignAsync(assigned, rooms[0], Token);
        var later = await hotel.BookAsync(hotel.Today.AddDays(10), 1, cancellationToken: Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);

        var period = await StartAsync(supervisor, rooms[0], "OutOfService", tomorrow, null, "Painting");
        var conflict = await ConflictAsync(hotel);
        var refused = await hotel.Desk.PutJsonAsync($"/api/reservations/{later.ReservationId}/lines/{later.LineId}/room", new { roomId = rooms[0], allowTypeChange = false }, Token);
        var suggestions = await hotel.Desk.GetJsonAsync($"/api/reservations/{later.ReservationId}/lines/{later.LineId}/room-suggestions", Token);

        Assert.Equal(JsonValueKind.Null, period.Body.GetProperty("to").ValueKind);
        Assert.Equal("RoomOutOfService", conflict.GetProperty("reason").GetString());
        Assert.Equal(assigned.ReservationId, Assert.Single(conflict.GetProperty("affectedReservationIds").EnumerateArray()).GetGuid());
        Assert.Equal(0, (await OutOfOrderAsync(hotel, hotel.Today, 30)).Sum()); // M3: inventory untouched
        Assert.Equal("reservations.room_out_of_service", refused.Code);
        Assert.DoesNotContain(rooms[0], suggestions.Body.EnumerateArray().Select(room => room.GetProperty("roomId").GetGuid()));
    }

    [Fact]
    public async Task M4_a_room_out_of_service_today_cannot_be_checked_into_even_with_a_reason()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var booking = await hotel.ArrivalAsync(room, cancellationToken: Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        var period = await StartAsync(supervisor, room, "OutOfService", hotel.Today, null, "Leak");

        var blocked = await hotel.CheckInAsync(booking, overrideReason: "Guest insists", cancellationToken: Token);
        await supervisor.PostJsonAsync($"/api/maintenance/periods/{Id(period.Body)}/return-to-service", new { }, Token);
        var afterReturn = await hotel.CheckInAsync(booking, cancellationToken: Token);

        Assert.Equal("frontdesk.room_out_of_service", blocked.Code);
        Assert.Equal(HttpStatusCode.Created, afterReturn.Status);
    }

    [Fact]
    public async Task Periods_of_a_room_never_overlap_start_today_or_later_and_out_of_order_needs_an_end()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        await StartAsync(supervisor, room, "OutOfService", hotel.Today.AddDays(5), hotel.Today.AddDays(8));

        var overlapping = await PostPeriodAsync(supervisor, room, "OutOfOrder", hotel.Today.AddDays(7), hotel.Today.AddDays(9));
        var openEnded = await PostPeriodAsync(supervisor, room, "OutOfService", hotel.Today.AddDays(1), null);
        var past = await PostPeriodAsync(supervisor, room, "OutOfOrder", hotel.Today.AddDays(-1), hotel.Today.AddDays(1));
        var noEnd = await PostPeriodAsync(supervisor, room, "OutOfOrder", hotel.Today.AddDays(20), null);
        var adjacent = await PostPeriodAsync(supervisor, room, "OutOfOrder", hotel.Today.AddDays(8), hotel.Today.AddDays(9));
        var exception = await Assert.ThrowsAsync<PostgresException>(() => InsertPeriodAsync(hotel, room, hotel.Today.AddDays(6), hotel.Today.AddDays(7)));

        Assert.Equal("maintenance.period_overlaps", overlapping.Code);
        Assert.Equal("maintenance.period_overlaps", openEnded.Code); // an open end overlaps every later period
        Assert.Equal("maintenance.period_in_past", past.Code);
        Assert.Equal(HttpStatusCode.BadRequest, noEnd.Status);
        Assert.Equal(HttpStatusCode.Created, adjacent.Status); // [5, 8) and [8, 9) touch, nights do not overlap
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, exception.SqlState);
    }

    [Fact]
    public async Task Work_orders_are_assigned_by_the_supervisor_and_executed_by_the_assignee_without_returning_the_room()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        using var technician = await database.SignInAsync(hotel.Hotel.Tenant, "TEC", Token);
        using var other = await database.SignInAsync(hotel.Hotel.Tenant, "TEC", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);

        var reported = await housekeeper.PostJsonAsync("/api/work-orders", new { roomId = room, category = "Hvac", priority = "High", description = "AC broken" }, Token, Key());
        var id = Id(reported.Body);
        var period = await StartAsync(supervisor, room, "OutOfOrder", hotel.Today, hotel.Today.AddDays(2), "AC broken", id);
        var housekeeperListsAll = await housekeeper.GetJsonAsync("/api/work-orders", Token);
        var technicianAssigns = await technician.PutJsonAsync($"/api/work-orders/{id}/assignee", new { assigneeId = UserIdOf(technician) }, Token);
        var assigned = await supervisor.PutJsonAsync($"/api/work-orders/{id}/assignee", new { assigneeId = UserIdOf(technician) }, Token);
        var startByOther = await other.PostJsonAsync($"/api/work-orders/{id}/start", new { }, Token);
        var mine = await technician.GetJsonAsync("/api/work-orders/mine", Token);
        var started = await technician.PostJsonAsync($"/api/work-orders/{id}/start", new { }, Token);
        var completed = await technician.PostJsonAsync($"/api/work-orders/{id}/completion", new { }, Token);
        var periods = await supervisor.GetJsonAsync("/api/maintenance/periods", Token);

        Assert.Equal(HttpStatusCode.Created, reported.Status);
        Assert.Equal(HttpStatusCode.Forbidden, housekeeperListsAll.Status);
        Assert.Equal(HttpStatusCode.Forbidden, technicianAssigns.Status);
        Assert.Equal("Assigned", assigned.Body.GetProperty("status").GetString());
        Assert.Equal("maintenance.not_your_work_order", startByOther.Code);
        Assert.Equal(id, Id(Assert.Single(mine.Body.EnumerateArray())));
        Assert.Equal("InProgress", started.Body.GetProperty("status").GetString());
        Assert.Equal("Completed", completed.Body.GetProperty("status").GetString());
        var open = Assert.Single(periods.Body.EnumerateArray());
        Assert.Equal(Id(period.Body), Id(open)); // completing the work order does not return the room (owner)
        Assert.Equal(JsonValueKind.Null, open.GetProperty("returnedAt").ValueKind);
        Assert.Single(await database.EventsAsync("maintenance", "maintenance.work-order-created", hotel.Hotel.Tenant.TenantId, Token));
        Assert.Single(await database.EventsAsync("maintenance", "maintenance.work-order-completed", hotel.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task A_receptionist_reports_a_problem_but_cannot_set_a_room_out_of_order()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];

        var reported = await hotel.Desk.PostJsonAsync("/api/work-orders", new { roomId = room, category = "Plumbing", priority = "Normal", description = "Dripping tap" }, Token, Key());
        var period = await PostPeriodAsync(hotel.Desk, room, "OutOfOrder", hotel.Today, hotel.Today.AddDays(1));

        Assert.Equal(HttpStatusCode.Created, reported.Status);
        Assert.Equal(HttpStatusCode.Forbidden, period.Status);
    }

    private static async Task<ApiResponse> StartAsync(HttpClient client, Guid room, string state, DateOnly from, DateOnly? to, string reason = "Repair", Guid? workOrderId = null)
    {
        var response = await PostPeriodAsync(client, room, state, from, to, reason, workOrderId);
        Assert.True(response.Status == HttpStatusCode.Created, response.ToString());
        return response;
    }

    private static Task<ApiResponse> PostPeriodAsync(HttpClient client, Guid room, string state, DateOnly from, DateOnly? to, string reason = "Repair", Guid? workOrderId = null) =>
        client.PostJsonAsync("/api/maintenance/periods", new { roomId = room, state, from, to, reason, workOrderId }, Token, Key());

    private async Task<JsonElement> ConflictAsync(StayHotel hotel)
    {
        var events = await Eventually.UntilAsync(
            () => database.EventsAsync("reservations", "reservations.inventory-conflict-detected", hotel.Hotel.Tenant.TenantId, Token),
            found => found.Count > 0,
            Token);
        return Assert.Single(events);
    }

    private static async Task AuditAsync(StayHotel hotel)
    {
        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
    }

    /// <summary><c>out_of_order</c> of the DBL type for <paramref name="days"/> nights from <paramref name="from"/>.</summary>
    private async Task<int[]> OutOfOrderAsync(StayHotel hotel, DateOnly from, int days)
    {
        var counts = new int[days];
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT date, out_of_order FROM reservations.room_type_inventory WHERE room_type_id = @t AND date >= @f AND date < @to", connection);
        command.Parameters.AddWithValue("t", hotel.Type("DBL"));
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("to", from.AddDays(days));
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            counts[reader.GetFieldValue<DateOnly>(0).DayNumber - from.DayNumber] = reader.GetInt32(1);
        }

        return counts;
    }

    private async Task InsertPeriodAsync(StayHotel hotel, Guid room, DateOnly from, DateOnly to)
    {
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO maintenance.operational_periods (id, tenant_id, property_id, room_id, state, from_date, to_date, reason, created_at)
            VALUES (gen_random_uuid(), @t, @p, @r, 'OutOfOrder', @f, @to, 'raw', @now)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("r", room);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("to", to);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(Token);
        await transaction.CommitAsync(Token);
    }

    private static JsonElement Segment(JsonElement reservation) => reservation.GetProperty("lines")[0].GetProperty("rooms")[0];

    private static Guid Id(JsonElement body) => body.GetProperty("id").GetGuid();

    private static string Key() => Guid.NewGuid().ToString("N");

    private static string Iso(DateOnly date) => date.ToString("O", CultureInfo.InvariantCulture);

    private static Guid UserIdOf(HttpClient client)
    {
        var payload = client.DefaultRequestHeaders.Authorization!.Parameter!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return Guid.Parse(json.RootElement.GetProperty("sub").GetString()!);
    }
}
