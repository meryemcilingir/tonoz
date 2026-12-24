using System.Globalization;
using System.Net;
using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.Modules.Maintenance.Tests;

/// <summary>
/// Tasks 2.4/2.7: what the maintenance screens and notifications rely on — the server checks every assignee against
/// Identity (owner, 2026-12-15), the assignee list, the work order detail, the "return to service?" signal when the linked
/// work order is done, and the warning for long open-ended out-of-service periods.
/// </summary>
public sealed class MaintenanceUiSupportTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_technicians_of_this_property_can_be_assigned_work_orders_others_get_422()
    {
        var hotel = await database.StayHotelAsync(Token);
        var tenant = hotel.Hotel.Tenant;
        using var supervisor = await database.SignInAsync(tenant, "MTS", Token);
        var reported = await supervisor.PostJsonAsync(
            "/api/work-orders", new { roomId = hotel.Hotel.Type("DBL").RoomIds[0], category = "Hvac", priority = "High", description = "AC broken" }, Token, Key());
        var id = reported.Body.GetProperty("id").GetGuid();

        var technician = await database.CreateStaffAsync(tenant, "TEC", Token);
        var housekeeper = await database.CreateStaffAsync(tenant, "HK", Token);
        var otherTenant = await database.CreateTenantAsync(Token);
        var otherTenantTechnician = await database.CreateStaffAsync(otherTenant, "TEC", Token);
        var secondProperty = await database.CreatePropertyAsync(tenant.TenantId, Token);
        var otherPropertyTechnician = await database.CreateUserAsync(Token);
        await database.AddMembershipAsync(otherPropertyTechnician, tenant.TenantId, Token);
        await database.AssignRoleAsync(otherPropertyTechnician, tenant.TenantId, "TEC", secondProperty, Token);

        var refused = new[]
        {
            await AssignAsync(supervisor, id, housekeeper.UserId),
            await AssignAsync(supervisor, id, otherTenantTechnician.UserId),
            await AssignAsync(supervisor, id, otherPropertyTechnician.UserId),
            await AssignAsync(supervisor, id, Guid.NewGuid()),
        };
        var eventsAfterRefusals = await database.EventsAsync("maintenance", "maintenance.work-order-assigned", tenant.TenantId, Token);
        var assigned = await AssignAsync(supervisor, id, technician.UserId);
        var assignees = await supervisor.GetJsonAsync("/api/work-orders/assignees", Token);
        var detailBySupervisor = await supervisor.GetJsonAsync($"/api/work-orders/{id}", Token);
        using var otherTechnician = await database.SignInAsync(tenant, "TEC", Token);
        var detailByOther = await otherTechnician.GetJsonAsync($"/api/work-orders/{id}", Token);

        Assert.All(refused, response =>
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.Status);
            Assert.Equal("maintenance.assignee_not_eligible", response.Code);
        });
        Assert.Empty(eventsAfterRefusals);
        Assert.Equal(HttpStatusCode.OK, assigned.Status);
        var assignedEvent = Assert.Single(await database.EventsAsync("maintenance", "maintenance.work-order-assigned", tenant.TenantId, Token));
        Assert.Equal(technician.UserId, assignedEvent.GetProperty("assigneeId").GetGuid());
        var ids = assignees.Body.EnumerateArray().Select(member => member.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(technician.UserId, ids);
        Assert.DoesNotContain(housekeeper.UserId, ids);
        Assert.DoesNotContain(otherTenantTechnician.UserId, ids);
        Assert.DoesNotContain(otherPropertyTechnician.UserId, ids);
        Assert.Equal(id, detailBySupervisor.Body.GetProperty("id").GetGuid());
        Assert.Equal("maintenance.not_your_work_order", detailByOther.Code); // another technician's work order
    }

    [Fact]
    public async Task Completing_the_work_order_of_a_blocked_room_names_the_open_period_and_flags_it_for_return()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        var reported = await supervisor.PostJsonAsync("/api/work-orders", new { roomId = room, category = "Hvac", priority = "High", description = "AC broken" }, Token, Key());
        var id = reported.Body.GetProperty("id").GetGuid();
        var period = await supervisor.PostJsonAsync(
            "/api/maintenance/periods", new { roomId = room, state = "OutOfOrder", from = hotel.Today, to = hotel.Today.AddDays(3), reason = "AC broken", workOrderId = id }, Token, Key());
        var technician = await database.CreateStaffAsync(hotel.Hotel.Tenant, "TEC", Token);
        await supervisor.PutJsonAsync($"/api/work-orders/{id}/assignee", new { assigneeId = technician.UserId }, Token);
        var before = await supervisor.GetJsonAsync("/api/maintenance/periods", Token);
        var done = await supervisor.PostJsonAsync($"/api/work-orders/{id}/completion", new { }, Token); // the supervisor acts for the technician
        Assert.True(done.Status == HttpStatusCode.OK, done.ToString());
        var after = await supervisor.GetJsonAsync("/api/maintenance/periods", Token);

        Assert.Equal(HttpStatusCode.Created, period.Status);
        Assert.False(Assert.Single(before.Body.EnumerateArray()).GetProperty("workOrderCompleted").GetBoolean());
        Assert.True(Assert.Single(after.Body.EnumerateArray()).GetProperty("workOrderCompleted").GetBoolean());
        var completed = Assert.Single(await database.EventsAsync("maintenance", "maintenance.work-order-completed", hotel.Hotel.Tenant.TenantId, Token));
        Assert.Equal(period.Body.GetProperty("id").GetGuid(), completed.GetProperty("openPeriodId").GetGuid());
    }

    [Fact]
    public async Task An_open_ended_out_of_service_period_past_the_threshold_is_reported_once_when_the_day_closes()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        var longOne = await InsertOutOfServiceAsync(hotel, rooms[0], hotel.Today.AddDays(-8));
        await InsertOutOfServiceAsync(hotel, rooms[1], hotel.Today.AddDays(-2)); // below the 7-day default

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        var warnings = await Eventually.UntilAsync(
            () => database.EventsAsync("maintenance", "maintenance.room-out-of-service-prolonged", hotel.Hotel.Tenant.TenantId, Token),
            found => found.Count > 0,
            Token);
        var periods = await supervisor.GetJsonAsync("/api/maintenance/periods", Token);

        var warning = Assert.Single(warnings);
        Assert.Equal(longOne, warning.GetProperty("periodId").GetGuid());
        Assert.Equal(9, warning.GetProperty("days").GetInt32()); // the new business date is tomorrow
        var listed = periods.Body.EnumerateArray().ToDictionary(period => period.GetProperty("id").GetGuid());
        Assert.True(listed[longOne].GetProperty("prolonged").GetBoolean());
        Assert.Equal(1, listed.Values.Count(period => period.GetProperty("prolonged").GetBoolean()));
        Assert.True(await WarnedAsync(longOne)); // flagged: a redelivery or a later day publishes nothing
    }

    [Fact]
    public async Task M2_the_out_of_order_screen_lists_the_reservations_a_block_affects_without_guest_data()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var affected = await hotel.BookAsync(hotel.Today.AddDays(1), 2, cancellationToken: Token);
        await hotel.AssignAsync(affected, rooms[0], Token);
        var elsewhere = await hotel.BookAsync(hotel.Today.AddDays(1), 2, cancellationToken: Token);
        await hotel.AssignAsync(elsewhere, rooms[1], Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);

        var period = await supervisor.PostJsonAsync(
            "/api/maintenance/periods", new { roomId = rooms[0], state = "OutOfOrder", from = hotel.Today, to = hotel.Today.AddDays(2), reason = "AC broken" }, Token, Key());
        var conflicts = await Eventually.UntilAsync(
            () => supervisor.GetJsonAsync("/api/reservations/room-conflicts", Token),
            response => response.Status == HttpStatusCode.OK && response.Body.GetArrayLength() > 0,
            Token);
        var forbidden = await housekeeper.GetJsonAsync("/api/reservations/room-conflicts", Token);
        await hotel.AssignAsync(affected, rooms[2], Token); // the front desk reassigns
        var resolved = await supervisor.GetJsonAsync("/api/reservations/room-conflicts", Token);

        var conflict = Assert.Single(conflicts.Body.EnumerateArray());
        Assert.Equal(affected.ReservationId, conflict.GetProperty("reservationId").GetGuid());
        Assert.Equal(rooms[0], conflict.GetProperty("roomId").GetGuid());
        Assert.Equal(period.Body.GetProperty("id").GetGuid(), conflict.GetProperty("periodId").GetGuid());
        Assert.Equal("OutOfOrder", conflict.GetProperty("blockedBy").GetString());
        Assert.False(conflict.TryGetProperty("booker", out _));
        Assert.DoesNotContain("Hopper", conflicts.Body.GetRawText(), StringComparison.Ordinal); // no guest name
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.Status);
        Assert.Equal(0, resolved.Body.GetArrayLength());
    }

    private static Task<ApiResponse> AssignAsync(HttpClient supervisor, Guid workOrder, Guid assignee) =>
        supervisor.PutJsonAsync($"/api/work-orders/{workOrder}/assignee", new { assigneeId = assignee }, Token);

    private async Task<Guid> InsertOutOfServiceAsync(StayHotel hotel, Guid room, DateOnly from)
    {
        var id = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO maintenance.operational_periods (id, tenant_id, property_id, room_id, state, from_date, to_date, reason, created_at)
            VALUES (@id, @t, @p, @r, 'OutOfService', @f, NULL, 'Bathroom refit', @now)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("r", room);
        command.Parameters.AddWithValue("f", from);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(Token);
        await transaction.CommitAsync(Token);
        return id;
    }

    private async Task<bool> WarnedAsync(Guid periodId)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT prolonged_warned_at FROM maintenance.operational_periods WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", periodId);
        command.BindRunClock();
        return await command.ExecuteScalarAsync(Token) is not (null or DBNull);
    }

    private static string Key() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
}
