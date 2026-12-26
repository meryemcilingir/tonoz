using System.Globalization;
using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Notifications.Features;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using NpgsqlTypes;

namespace HospitalityOS.Modules.Notifications.Tests;

/// <summary>
/// Task 3.9 (ADR-0031): the shift handover — open requests, orders, late charges and work orders kept from events,
/// a snapshot when prepared, one approval by someone else with <c>handover.approve</c> — and the notification center.
/// </summary>
public sealed class HandoverTests(PostgresFixture database)
{
    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Handover_lists_what_is_still_open_requests_orders_late_charges_work_orders_and_leaves_out_what_was_finished()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        using var technician = await database.SignInAsync(hotel.Hotel.Tenant, "TEC", Token);
        using var frontOffice = await database.SignInAsync(hotel.Hotel.Tenant, "FDM", Token);

        // Through the real endpoints: a request for an in-house guest and two work orders, one of them completed.
        var booking = await hotel.ArrivalAsync(room, cancellationToken: Token);
        Assert.Equal(HttpStatusCode.Created, (await hotel.CheckInAsync(booking, cancellationToken: Token)).Status);
        var request = await hotel.Desk.PostJsonAsync("/api/guest-services/requests", new { category = "Towels", roomId = room }, Token, Key());
        Assert.True(request.Status == HttpStatusCode.Created, request.ToString());
        var openOrder = await WorkOrderAsync(hotel.Desk, room, "Leaking tap");
        var doneOrder = await WorkOrderAsync(hotel.Desk, room, "Light bulb");
        Assert.Equal(HttpStatusCode.OK, (await supervisor.PutJsonAsync($"/api/work-orders/{doneOrder}/assignee", new { assigneeId = await UserIdAsync(technician) }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await technician.PostJsonAsync($"/api/work-orders/{doneOrder}/completion", new { }, Token)).Status);

        // As Dining and Billing announce them: a placed order and a delivered one, a late charge and a settled one.
        var (placed, delivered) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await PublishAsync(hotel, "dining", "dining.order-placed", new { orderId = placed, stayId = (Guid?)null, roomId = room, total = 18.5m, currency = "EUR", channel = "GuestApp", businessDate = hotel.Today });
        await PublishAsync(hotel, "dining", "dining.order-placed", new { orderId = delivered, stayId = (Guid?)null, roomId = room, total = 9m, currency = "EUR", channel = "GuestApp", businessDate = hotel.Today });
        await PublishAsync(hotel, "dining", "dining.order-delivered", new { orderId = delivered, stayId = Guid.CreateVersion7(), total = 9m, currency = "EUR", chargeToRoom = true, businessDate = hotel.Today, roomNumber = "101" });
        var (lateOpen, lateSettled) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await PublishAsync(hotel, "billing", "billing.late-charge-recorded", LateCharge(lateOpen, 29m));
        await PublishAsync(hotel, "billing", "billing.late-charge-recorded", LateCharge(lateSettled, 12m));
        await PublishAsync(hotel, "billing", "billing.late-charge-resolved", new { lateChargeId = lateSettled, stayId = Guid.CreateVersion7(), kind = "Charge", outcome = "Settled", amount = 12m, currency = "EUR", category = "FoodAndBeverage", aboveLimit = false });

        // Settled: every published event delivered (a count of 1, 1, 1, 1 can also be a moment between an order's "placed"
        // and its "delivered"), then the list is exactly what is open.
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString,
                """
                SELECT (SELECT count(*) FROM dining.outbox_messages WHERE tenant_id = @t AND status IN ('Pending', 'Processing'))
                     + (SELECT count(*) FROM billing.outbox_messages WHERE tenant_id = @t AND status IN ('Pending', 'Processing'))
                     + (SELECT count(*) FROM maintenance.outbox_messages WHERE tenant_id = @t AND status IN ('Pending', 'Processing'))
                     + (SELECT count(*) FROM guestservices.outbox_messages WHERE tenant_id = @t AND status IN ('Pending', 'Processing'))
                """,
                Token,
                ("t", hotel.Hotel.Tenant.TenantId.Value)),
            pending => pending == 0,
            Token);
        var open = await Eventually.UntilAsync(
            () => hotel.Desk.GetJsonAsync("/api/handovers/open-items", Token),
            response => response.Status == HttpStatusCode.OK && Counts(response.Body) == (1, 1, 1, 1),
            Token);
        Assert.Equal((1, 1, 1, 1), Counts(open.Body));
        Assert.Contains(open.Body.EnumerateArray(), item => item.GetProperty("sourceId").GetGuid() == openOrder);
        Assert.Contains(open.Body.EnumerateArray(), item => item.GetProperty("kind").GetString() == "LateCharge" && item.GetProperty("amount").GetDecimal() == 29m);
        Assert.DoesNotContain(open.Body.EnumerateArray(), item => item.GetProperty("sourceId").GetGuid() is var id && (id == doneOrder || id == delivered || id == lateSettled));

        // Reception hands over; the front office manager (may approve) is told, the author is not.
        var prepared = await hotel.Desk.PostJsonAsync("/api/handovers", new { shift = "Morning", note = "Room 101 waits for a plumber after 14:00." }, Token, Key());
        Assert.True(prepared.Status == HttpStatusCode.Created, prepared.ToString());
        var handover = prepared.Body.GetProperty("id").GetGuid();
        Assert.Equal(4, prepared.Body.GetProperty("items").GetArrayLength());
        var told = await Eventually.UntilAsync(
            () => frontOffice.GetJsonAsync("/api/notifications", Token),
            response => response.Body.GetProperty("items").EnumerateArray().Any(item => item.GetProperty("kind").GetString() == "handover-posted"),
            Token);
        Assert.Equal($"/handovers/{handover}", told.Body.GetProperty("items").EnumerateArray().First(item => item.GetProperty("kind").GetString() == "handover-posted").GetProperty("link").GetString());
        Assert.DoesNotContain((await hotel.Desk.GetJsonAsync("/api/notifications", Token)).Body.GetProperty("items").EnumerateArray(), item => item.GetProperty("kind").GetString() == "handover-posted");

        // The snapshot stays as prepared: a work order finished afterwards is still listed, marked as done since.
        Assert.Equal(HttpStatusCode.OK, (await supervisor.PutJsonAsync($"/api/work-orders/{openOrder}/assignee", new { assigneeId = await UserIdAsync(technician) }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await technician.PostJsonAsync($"/api/work-orders/{openOrder}/completion", new { }, Token)).Status);
        var detail = await Eventually.UntilAsync(
            () => frontOffice.GetJsonAsync($"/api/handovers/{handover}", Token),
            response => response.Body.GetProperty("items").EnumerateArray().Any(item => item.GetProperty("sourceId").GetGuid() == openOrder && item.GetProperty("closedAt").ValueKind != JsonValueKind.Null),
            Token);
        Assert.Equal(4, detail.Body.GetProperty("items").GetArrayLength());
        Assert.Equal("Room 101 waits for a plumber after 14:00.", detail.Body.GetProperty("note").GetString());
        Assert.True(detail.Body.GetProperty("mayApprove").GetBoolean());
        Assert.False((await hotel.Desk.GetJsonAsync($"/api/handovers/{handover}", Token)).Body.GetProperty("mayApprove").GetBoolean());
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task Handover_approved_twice_by_its_author_or_by_someone_without_the_permission_is_refused()
    {
        var hotel = await database.StayHotelAsync(Token);
        using var frontOffice = await database.SignInAsync(hotel.Hotel.Tenant, "FDM", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        using var housekeeping = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        var handover = await PrepareAsync(frontOffice);

        // Without handover.approve: 403 (a receptionist, a housekeeper) — nothing changes.
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(hotel.Desk, handover)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(housekeeper, handover)).Status);

        // Its author holds the permission but may not approve their own handover.
        var own = await ApproveAsync(frontOffice, handover);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, own.Status);
        Assert.Equal("notifications.handover_own", own.Code);
        Assert.Equal(JsonValueKind.Null, (await frontOffice.GetJsonAsync($"/api/handovers/{handover}", Token)).Body.GetProperty("approvedAt").ValueKind);

        // Approved once; the second approval — by someone else, later — is refused.
        var approved = await ApproveAsync(housekeeping, handover);
        Assert.True(approved.Status == HttpStatusCode.OK, approved.ToString());
        Assert.Equal(await UserIdAsync(housekeeping), approved.Body.GetProperty("approvedBy").GetGuid());
        var twice = await ApproveAsync(hotel.Manager, handover);
        Assert.Equal(HttpStatusCode.Conflict, twice.Status);
        Assert.Equal("notifications.handover_already_approved", twice.Code);
        Assert.Equal(await UserIdAsync(housekeeping), (await hotel.Manager.GetJsonAsync($"/api/handovers/{handover}", Token)).Body.GetProperty("approvedBy").GetGuid());

        // The author is told; the approval is in the audit log with who approved.
        await Eventually.UntilAsync(
            () => frontOffice.GetJsonAsync("/api/notifications", Token),
            response => response.Body.GetProperty("items").EnumerateArray().Any(item => item.GetProperty("kind").GetString() == "handover-approved"),
            Token);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM audit.audit_logs WHERE tenant_id = @t AND entity_type = 'notifications.handovers' AND action = 'Updated' AND user_id = @u",
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value),
            ("u", await UserIdAsync(housekeeping))));

        // Two approvals at the same moment: exactly one wins, the other is refused.
        var race = await PrepareAsync(frontOffice);
        var answers = await Task.WhenAll(ApproveAsync(housekeeping, race), ApproveAsync(hotel.Manager, race));
        Assert.Single(answers, answer => answer.Status == HttpStatusCode.OK);
        Assert.Single(answers, answer => answer.Status == HttpStatusCode.Conflict);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task Notification_center_pages_back_filters_unread_and_old_notifications_are_deleted_after_90_days()
    {
        var clock = new FakeClock(TestClock.Now);
        await using var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        var hotel = await database.StayHotelAsync(Token, api);
        var me = await UserIdAsync(hotel.Desk);
        await SeedNotificationsAsync(hotel, me, count: 35, unreadEvery: 5, newest: TestClock.Now);
        await SeedNotificationsAsync(hotel, me, count: 2, unreadEvery: 1, newest: TestClock.Now.AddDays(-100));

        var first = (await hotel.Desk.GetJsonAsync("/api/notifications", Token)).Body;
        Assert.Equal(30, first.GetProperty("items").GetArrayLength());
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal(9, first.GetProperty("unread").GetInt32()); // 7 recent + 2 old
        var last = first.GetProperty("items")[29].GetProperty("createdAt").GetDateTimeOffset();
        var second = (await hotel.Desk.GetJsonAsync($"/api/notifications?before={Uri.EscapeDataString(last.ToString("O", CultureInfo.InvariantCulture))}", Token)).Body;
        Assert.Equal(7, second.GetProperty("items").GetArrayLength());
        Assert.False(second.GetProperty("hasMore").GetBoolean());
        Assert.True(second.GetProperty("items").EnumerateArray().All(item => item.GetProperty("createdAt").GetDateTimeOffset() < last));
        var unread = (await hotel.Desk.GetJsonAsync("/api/notifications?unreadOnly=true", Token)).Body;
        Assert.Equal(9, unread.GetProperty("items").GetArrayLength());
        Assert.True(unread.GetProperty("items").EnumerateArray().All(item => item.GetProperty("readAt").ValueKind == JsonValueKind.Null));

        // Retention: the two from 100 days ago go, the rest stay.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new PruneNotifications(), Token)).IsSuccess);
        }

        Assert.Equal(35L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE recipient_id = @u", Token, ("u", me)));
        hotel.Desk.Dispose();
    }

    // ---------- steps ----------

    private static async Task<Guid> PrepareAsync(HttpClient author)
    {
        var prepared = await author.PostJsonAsync("/api/handovers", new { shift = "Evening", note = (string?)null }, Token, Key());
        Assert.True(prepared.Status == HttpStatusCode.Created, prepared.ToString());
        return prepared.Body.GetProperty("id").GetGuid();
    }

    private static Task<ApiResponse> ApproveAsync(HttpClient client, Guid handover) => client.PostJsonAsync($"/api/handovers/{handover}/approval", new { }, Token);

    private static async Task<Guid> WorkOrderAsync(HttpClient reporter, Guid room, string description)
    {
        var created = await reporter.PostJsonAsync("/api/work-orders", new { roomId = room, category = "Plumbing", priority = "High", description }, Token, Key());
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        return created.Body.GetProperty("id").GetGuid();
    }

    private static object LateCharge(Guid id, decimal amount) => new
    {
        lateChargeId = id,
        stayId = Guid.CreateVersion7(),
        folioId = Guid.CreateVersion7(),
        kind = "Charge",
        amount,
        currency = "EUR",
        category = "FoodAndBeverage",
        sourceType = "RoomServiceOrder",
        sourceId = Guid.CreateVersion7().ToString(),
        roomNumber = "101",
    };

    /// <summary>An event in another module's outbox, as that module would publish it; the shared host delivers it.</summary>
    private async Task PublishAsync(StayHotel hotel, string schema, string type, object payload)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
#pragma warning disable CA2100 // The schema is a constant of the test.
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO {schema}.outbox_messages (id, tenant_id, property_id, type, schema_version, payload, correlation_id, causation_id, actor_type, actor_id, occurred_at, status, attempts, next_attempt_at)
            VALUES (@id, @tenant, @property, @type, 1, @payload, NULL, NULL, 'System', NULL, @now, 'Pending', 0, @now);
            SELECT pg_notify('hos_outbox', @schema);
            """,
            connection);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("property", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(payload, _web));
        command.Parameters.AddWithValue("now", TestClock.Now);
        command.Parameters.AddWithValue("schema", schema);
        await command.ExecuteNonQueryAsync(Token);
    }

    private async Task SeedNotificationsAsync(StayHotel hotel, Guid recipient, int count, int unreadEvery, DateTimeOffset newest)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        for (var index = 0; index < count; index++)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO notifications.notifications (id, tenant_id, property_id, recipient_id, kind, severity, parameters, link, source_event_id, created_at, read_at)
                VALUES (@id, @tenant, @property, @recipient, 'room-ready', 'info', '{"room":"101"}', '/front-desk', @source, @at, @read)
                """,
                connection);
            var at = newest.AddMinutes(-index);
            command.Parameters.AddWithValue("id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("tenant", hotel.Hotel.Tenant.TenantId.Value);
            command.Parameters.AddWithValue("property", hotel.Hotel.Tenant.PropertyId.Value);
            command.Parameters.AddWithValue("recipient", recipient);
            command.Parameters.AddWithValue("source", Guid.CreateVersion7());
            command.Parameters.AddWithValue("at", at);
            command.Parameters.AddWithValue("read", index % unreadEvery == 0 ? DBNull.Value : at);
            await command.ExecuteNonQueryAsync(Token);
        }
    }

    private static (int Requests, int Orders, int LateCharges, int WorkOrders) Counts(JsonElement items)
    {
        int Of(string kind) => items.EnumerateArray().Count(item => item.GetProperty("kind").GetString() == kind);
        return (Of("Request"), Of("Order"), Of("LateCharge"), Of("WorkOrder"));
    }

    private static Task<Guid> UserIdAsync(HttpClient client)
    {
        var payload = client.DefaultRequestHeaders.Authorization!.Parameter!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = JsonDocument.Parse(Convert.FromBase64String(payload));
        return Task.FromResult(Guid.Parse(json.RootElement.GetProperty("sub").GetString()!, CultureInfo.InvariantCulture));
    }

    private static string Key() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
}
