using System.Net;
using HospitalityOS.IntegrationTests;
using Npgsql;
using static HospitalityOS.Modules.Dining.Tests.DiningTestKit;

namespace HospitalityOS.Modules.Dining.Tests;

/// <summary>
/// Task 3.5: room service and Billing — the charge on delivery (D3), its reversal when a delivered order is cancelled, the
/// guest's bill, and late charges (B7, ADR-0028): a charge that reaches Billing after check-out never fails, never lands
/// twice and never gets lost.
/// </summary>
public sealed class BillingIntegrationTests(PostgresFixture database)
{
    [Fact]
    public async Task D3_cancelling_a_delivered_order_reverses_its_room_charge_once_and_the_guest_bill_shows_both_lines()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        using var manager = await database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token);
        var order = await DeliveredAsync(guest, kitchen, menu, 2);
        var bill = await Eventually.UntilAsync(() => guest.GetJsonAsync("/api/guest/folio", Token), response => response.Status == HttpStatusCode.OK && Lines(response) == 1, Token);
        Assert.Equal("29.0000", bill.Body.GetProperty("balance").GetProperty("amount").GetString());

        // The kitchen may not cancel a delivered order; a cancellation before delivery is not this endpoint either.
        Assert.Equal(HttpStatusCode.Forbidden, (await CancelDeliveredAsync(kitchen, order, "Cold")).Status);
        var cancelled = await CancelDeliveredAsync(manager, order, "Cold food, guest complained");
        Assert.True(cancelled.Status == HttpStatusCode.OK, cancelled.ToString());
        Assert.Equal("dining.invalid_order_transition", (await CancelDeliveredAsync(manager, order, "Again")).Code);

        // D3: one reversal; the guest's bill keeps the charge (marked) and shows the reversal as a line of its own.
        bill = await Eventually.UntilAsync(() => guest.GetJsonAsync("/api/guest/folio", Token), response => Lines(response) == 2, Token);
        Assert.Equal("0.0000", bill.Body.GetProperty("balance").GetProperty("amount").GetString());
        var lines = bill.Body.GetProperty("lines");
        Assert.True(lines[0].GetProperty("isReversed").GetBoolean());
        Assert.Equal("Reversal", lines[1].GetProperty("type").GetString());
        Assert.Equal("Room service cancelled: Cold food, guest complained", lines[1].GetProperty("description").GetString());
        Assert.False(bill.Body.GetRawText().Contains("sourceId", StringComparison.OrdinalIgnoreCase)); // no internal ids for the guest
        await AllProcessedAsync(hotel);
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM billing.folio_entries WHERE type = 'Reversal' AND tenant_id = @t", hotel));

        // The food was served and not billed: the F&B manager's losses list shows it with its reason.
        var loss = Assert.Single((await manager.GetJsonAsync("/api/dining/losses", Token)).Body.EnumerateArray());
        Assert.Equal("AfterDelivery", loss.GetProperty("endReason").GetString());
    }

    [Fact]
    public async Task B7_a_delivery_charge_reaching_billing_after_check_out_goes_to_the_late_charges_once_never_to_the_failed_events()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        var order = await DeliveredAsync(guest, kitchen, menu, 2);
        var folio = await PaidFolioAsync(hotel, stay, "29.00");
        Assert.Equal(HttpStatusCode.OK, (await CheckOutAsync(hotel, stay)).Status);

        // The delivery of a second order reaches Billing only now, after the folio closed (the runner's phone was offline);
        // then the same message arrives twice more (redelivery), and the first order's delivery is replayed as well.
        var delivered = await DeliveredMessageAsync(hotel, order);
        var late = Guid.NewGuid();
        await RequeueAsync(hotel, delivered, "dining.order-delivered", $$"""{"orderId":"{{late}}"}""");
        await RequeueAsync(hotel, delivered, "dining.order-delivered", $$"""{"orderId":"{{late}}"}""");
        await RequeueAsync(hotel, delivered, "dining.order-delivered", "{}");
        await AllProcessedAsync(hotel);

        // Exactly one late charge for it, none for the first order; the folio stayed closed and untouched.
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM billing.late_charges WHERE tenant_id = @t AND source_id = @o", hotel, ("o", late.ToString())));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM billing.late_charges WHERE tenant_id = @t AND source_id = @o", hotel, ("o", order.ToString())));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM billing.folio_entries WHERE tenant_id = @t AND source_id = @o", hotel, ("o", late.ToString())));
        var closed = await hotel.Desk.GetJsonAsync($"/api/folios/{folio}", Token);
        Assert.Equal("Closed", closed.Body.GetProperty("status").GetString());
        Assert.Equal(2, closed.Body.GetProperty("entries").GetArrayLength());

        // The front desk's list shows it with the room; reception is told.
        var item = Assert.Single((await hotel.Desk.GetJsonAsync("/api/late-charges", Token)).Body.EnumerateArray());
        Assert.Equal(stay, item.GetProperty("stayId").GetGuid());
        Assert.Equal("Charge", item.GetProperty("kind").GetString());
        Assert.Equal("Open", item.GetProperty("status").GetString());
        Assert.Equal("29.0000", item.GetProperty("amount").GetProperty("amount").GetString());
        Assert.False(string.IsNullOrEmpty(item.GetProperty("roomNumber").GetString()));
        await Eventually.UntilAsync(() => CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = 'late-charge'", hotel), count => count > 0, Token);
    }

    [Fact]
    public async Task B7_check_out_and_delivery_at_the_same_moment_the_charge_lands_on_the_folio_or_in_late_charges_exactly_once()
    {
        var hotel = await database.StayHotelAsync(Token, roomTypes: ("DBL", 2, 6));
        var menu = await MenuAsync(hotel, sandwiches: 20);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        var stays = new List<(Guid Stay, Guid Order)>();
        foreach (var room in hotel.Hotel.Type("DBL").RoomIds)
        {
            var (stay, _) = await InHouseAsync(hotel, room, $"Race{room:N}"[..12]);
            using var guest = await GuestAppAsync(hotel, stay);
            var order = Id((await OrderAsync(guest, menu, menu.Sandwich)).Body);
            await ReadyAsync(kitchen, order);
            Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "pickup")).Status);
            stays.Add((stay, order));
        }

        // For every stay: the runner taps "Delivered" while reception confirms the check-out, at the same moment.
        var results = await Task.WhenAll(stays.Select(async pair =>
        {
            var attempts = await Task.WhenAll(StepAsync(kitchen, pair.Order, "delivery"), CheckOutRetryingAsync(hotel, pair.Stay));
            return (pair.Stay, pair.Order, Delivery: attempts[0], CheckOut: attempts[1]);
        }));
        await AllProcessedAsync(hotel);

        foreach (var (stay, order, delivery, checkOut) in results)
        {
            var onFolio = await CountAsync("SELECT count(*) FROM billing.folio_entries WHERE tenant_id = @t AND source_type = 'DiningOrder' AND source_id = @o", hotel, ("o", order.ToString()));
            var late = await CountAsync("SELECT count(*) FROM billing.late_charges WHERE tenant_id = @t AND source_type = 'DiningOrder' AND source_id = @o", hotel, ("o", order.ToString()));
            if (delivery.Status != HttpStatusCode.OK)
            {
                // The check-out's cancellation reached the order first: nothing delivered, nothing charged (an unbilled loss).
                Assert.Equal("Cancelled", await StatusAsync(database, order));
                Assert.Equal(0L, onFolio + late);
                continue;
            }

            Assert.Equal(1L, onFolio + late); // exactly once, never lost, never twice
            if (checkOut.Status == HttpStatusCode.OK)
            {
                Assert.Equal(1L, late); // the folio had closed: late charge
            }
            else
            {
                Assert.Equal("billing.balance_not_zero", checkOut.Code); // the charge came first: the folio stays open with it
                Assert.Equal(1L, onFolio);
                Assert.Equal("Open", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT status FROM billing.folios WHERE stay_id = @s", Token, ("s", stay)));
            }
        }
    }

    [Fact]
    public async Task B7_a_late_charge_is_settled_or_written_off_once_audited_and_the_fb_manager_sees_it_read_only()
    {
        var hotel = await database.StayHotelAsync(Token);
        var (stay, delivered) = await CheckedOutWithDeliveryAsync(hotel);
        var settled = Guid.NewGuid();
        var writtenOff = Guid.NewGuid();
        var large = Guid.NewGuid();
        await RequeueAsync(hotel, delivered, "dining.order-delivered", $$"""{"orderId":"{{settled}}"}""");
        await RequeueAsync(hotel, delivered, "dining.order-delivered", $$"""{"orderId":"{{writtenOff}}"}""");
        await RequeueAsync(hotel, delivered, "dining.order-delivered", $$"""{"orderId":"{{large}}","total":150.0}""");
        await AllProcessedAsync(hotel);
        var charges = (await hotel.Desk.GetJsonAsync($"/api/late-charges?stayId={stay}", Token)).Body;
        Assert.Equal(3, charges.GetArrayLength());
        var lateIds = await LateChargeIdsAsync(hotel);

        // The F&B manager reads F&B late charges (matrix note 5) but neither settles nor writes off.
        using var fbm = await database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token);
        Assert.Equal(3, (await fbm.GetJsonAsync("/api/late-charges", Token)).Body.GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await fbm.PostJsonAsync($"/api/late-charges/{lateIds[settled]}/settlement", new { method = "Card" }, Token, Key())).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await fbm.PostJsonAsync($"/api/late-charges/{lateIds[writtenOff]}/write-off", new { reason = "x" }, Token, Key())).Status);

        // Reception settles one (card, with reference), once; a write-off of the same one afterwards is refused.
        var settle = await hotel.Desk.PostJsonAsync($"/api/late-charges/{lateIds[settled]}/settlement", new { method = "Card", reference = "POS 4711" }, Token, Key());
        Assert.True(settle.Status == HttpStatusCode.OK, settle.ToString());
        Assert.Equal("Settled", settle.Body.GetProperty("status").GetString());
        Assert.Equal("billing.late_charge_resolved", (await hotel.Desk.PostJsonAsync($"/api/late-charges/{lateIds[settled]}/settlement", new { method = "Cash" }, Token, Key())).Code);
        Assert.Equal("billing.late_charge_resolved", (await hotel.Desk.PostJsonAsync($"/api/late-charges/{lateIds[settled]}/write-off", new { reason = "x" }, Token, Key())).Code);

        // Write-off: within the reversal limit (100) reception may; above it only FDM/GM (B6).
        var writeOff = await hotel.Desk.PostJsonAsync($"/api/late-charges/{lateIds[writtenOff]}/write-off", new { reason = "Guest unreachable" }, Token, Key());
        Assert.True(writeOff.Status == HttpStatusCode.OK, writeOff.ToString());
        Assert.Equal("billing.reversal_above_limit", (await hotel.Desk.PostJsonAsync($"/api/late-charges/{lateIds[large]}/write-off", new { reason = "Goodwill" }, Token, Key())).Code);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Manager.PostJsonAsync($"/api/late-charges/{lateIds[large]}/write-off", new { reason = "Goodwill" }, Token, Key())).Status);

        // Both decisions are in the audit log with who decided; the open list is empty now.
        var audited = await CountAsync(
            "SELECT count(*) FROM audit.audit_logs WHERE tenant_id = @t AND entity_type = 'billing.late_charge_resolutions' AND action = 'Created' AND user_id IS NOT NULL", hotel);
        Assert.Equal(3L, audited);
        Assert.Equal(0, (await hotel.Desk.GetJsonAsync("/api/late-charges?open=true", Token)).Body.GetArrayLength());
        Assert.Equal(3, (await hotel.Desk.GetJsonAsync("/api/late-charges?open=false", Token)).Body.GetArrayLength());
    }

    [Fact]
    public async Task D3_a_delivered_order_cancelled_after_check_out_becomes_a_late_credit_and_an_open_late_charge_is_cancelled_with_its_order()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        using var manager = await database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token);
        var order = await DeliveredAsync(guest, kitchen, menu, 2);
        await PaidFolioAsync(hotel, stay, "29.00");
        Assert.Equal(HttpStatusCode.OK, (await CheckOutAsync(hotel, stay)).Status);

        // Paid and checked out, then cancelled (complaint by e-mail): the hotel owes the guest 29 — a late credit.
        Assert.Equal(HttpStatusCode.OK, (await CancelDeliveredAsync(manager, order, "Wrong dish")).Status);
        await AllProcessedAsync(hotel);
        var credit = Assert.Single((await hotel.Desk.GetJsonAsync($"/api/late-charges?stayId={stay}", Token)).Body.EnumerateArray());
        Assert.Equal("Credit", credit.GetProperty("kind").GetString());
        Assert.Equal("29.0000", credit.GetProperty("amount").GetProperty("amount").GetString());

        // A late charge nobody settled yet is cancelled together with its order (no credit: nothing was paid).
        var late = Guid.NewGuid();
        var delivered = await DeliveredMessageAsync(hotel, order);
        await RequeueAsync(hotel, delivered, "dining.order-delivered", $$"""{"orderId":"{{late}}"}""");
        await AllProcessedAsync(hotel);
        var cancelled = await CancelledMessageAsync(hotel, order);
        await RequeueAsync(hotel, cancelled, "dining.order-cancelled", $$"""{"orderId":"{{late}}"}""");
        await RequeueAsync(hotel, cancelled, "dining.order-cancelled", $$"""{"orderId":"{{late}}"}""");
        await AllProcessedAsync(hotel);
        var all = (await hotel.Desk.GetJsonAsync($"/api/late-charges?stayId={stay}&open=false", Token)).Body.EnumerateArray().ToList();
        Assert.Equal(2, all.Count);
        Assert.Single(all, item => item.GetProperty("kind").GetString() == "Charge" && item.GetProperty("status").GetString() == "Cancelled");
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM billing.folio_entries WHERE tenant_id = @t AND type = 'Reversal'", hotel)); // the closed folio stays as it was
    }

    [Theory]
    [InlineData("UPDATE billing.late_charges SET description = 'edited'")]
    [InlineData("DELETE FROM billing.late_charges")]
    [InlineData("UPDATE billing.late_charge_resolutions SET reason = 'edited'")]
    [InlineData("DELETE FROM billing.late_charge_resolutions")]
    public async Task B7_the_application_role_cannot_update_or_delete_late_charges_or_their_resolutions(string sql)
    {
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{Guid.NewGuid()}', true)", transaction, Token);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(sql, transaction, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    private static int Lines(ApiResponse response) => response.Status == HttpStatusCode.OK ? response.Body.GetProperty("lines").GetArrayLength() : -1;

    private static string Key() => Guid.NewGuid().ToString("N");

    private static Task<ApiResponse> CancelDeliveredAsync(HttpClient staff, Guid order, string reason) =>
        staff.PostJsonAsync($"/api/dining/orders/{order}/delivered-cancellation", new { reason }, Token, Key());

    private static Task<ApiResponse> CheckOutAsync(StayHotel hotel, Guid stay) => hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Key());

    /// <summary>Six check-outs at once share the hotel's inventory rows: a busy answer is retried, as the front desk would.</summary>
    private static async Task<ApiResponse> CheckOutRetryingAsync(StayHotel hotel, Guid stay)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Key());
            if (response.Code != "reservations.inventory_busy" || attempt == 10)
            {
                return response;
            }
        }
    }

    private static async Task<Guid> DeliveredAsync(HttpClient guest, HttpClient kitchen, TestMenu menu, int sandwiches)
    {
        var order = Id((await OrderAsync(guest, menu, menu.Sandwich, sandwiches)).Body);
        await ReadyAsync(kitchen, order);
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "pickup")).Status);
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "delivery")).Status);
        return order;
    }

    /// <summary>Waits for the delivery charge on the folio, then pays it: the folio is ready to close.</summary>
    private static async Task<Guid> PaidFolioAsync(StayHotel hotel, Guid stay, string amount)
    {
        var folio = await Eventually.UntilAsync(
            () => hotel.Desk.GetJsonAsync($"/api/folios?stayId={stay}", Token),
            response => response.Status == HttpStatusCode.OK && response.Body.GetProperty("entries").GetArrayLength() == 1,
            Token);
        var id = Id(folio.Body);
        var payment = await hotel.Desk.PostJsonAsync($"/api/folios/{id}/payments", new { amount = new { amount, currency = "EUR" }, method = "Card" }, Token, Key());
        Assert.True(payment.Status == HttpStatusCode.OK, payment.ToString());
        return id;
    }

    private async Task<(Guid Stay, Guid DeliveredMessage)> CheckedOutWithDeliveryAsync(StayHotel hotel)
    {
        var menu = await MenuAsync(hotel);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        var order = await DeliveredAsync(guest, kitchen, menu, 2);
        await PaidFolioAsync(hotel, stay, "29.00");
        Assert.Equal(HttpStatusCode.OK, (await CheckOutAsync(hotel, stay)).Status);
        return (stay, await DeliveredMessageAsync(hotel, order));
    }

    private async Task<Dictionary<Guid, Guid>> LateChargeIdsAsync(StayHotel hotel)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT source_id, id FROM billing.late_charges WHERE tenant_id = @t", connection);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        var ids = new Dictionary<Guid, Guid>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            ids[Guid.Parse(reader.GetString(0))] = reader.GetGuid(1);
        }

        return ids;
    }

    private Task<Guid> DeliveredMessageAsync(StayHotel hotel, Guid order) => MessageAsync(hotel, "dining.order-delivered", order);

    private Task<Guid> CancelledMessageAsync(StayHotel hotel, Guid order) =>
        Eventually.UntilAsync(() => MessageOrEmptyAsync(hotel, "dining.order-cancelled", order), id => id != Guid.Empty, Token);

    private async Task<Guid> MessageAsync(StayHotel hotel, string type, Guid order) =>
        await Eventually.UntilAsync(() => MessageOrEmptyAsync(hotel, type, order), id => id != Guid.Empty, Token);

    private async Task<Guid> MessageOrEmptyAsync(StayHotel hotel, string type, Guid order) =>
        await SqlHelpers.ScalarAsync<Guid?>(
            database.SuperuserConnectionString,
            "SELECT id FROM dining.outbox_messages WHERE tenant_id = @t AND type = @type AND payload::jsonb ->> 'orderId' = @o ORDER BY sequence LIMIT 1",
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value),
            ("type", type),
            ("o", order.ToString())) ?? Guid.Empty;

    /// <summary>
    /// Puts a copy of a Dining outbox message back in the queue as a new message (new id, <paramref name="patch"/> merged into
    /// its payload): a delivery or cancellation reaching Billing late, or redelivered — the real processor and consumers.
    /// </summary>
    private async Task RequeueAsync(StayHotel hotel, Guid source, string type, string patch)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO dining.outbox_messages (id, tenant_id, property_id, type, schema_version, payload, correlation_id, causation_id, actor_type, actor_id,
                occurred_at, status, attempts, next_attempt_at)
            SELECT gen_random_uuid(), tenant_id, property_id, @type, schema_version, payload::jsonb || @patch::jsonb, correlation_id, causation_id, actor_type, actor_id,
                occurred_at, 'Pending', 0, occurred_at
            FROM dining.outbox_messages WHERE id = @source AND tenant_id = @t;
            SELECT pg_notify('hos_outbox', 'dining');
            """,
            connection);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("patch", patch);
        command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>Every Dining and Billing message of the hotel processed; none failed (B7: never in the failed events list).</summary>
    private async Task AllProcessedAsync(StayHotel hotel)
    {
        const string Pending = """
            SELECT (SELECT count(*) FROM dining.outbox_messages WHERE tenant_id = @t AND status <> 'Processed')
                 + (SELECT count(*) FROM billing.outbox_messages WHERE tenant_id = @t AND status <> 'Processed')
            """;
        await Eventually.UntilAsync(() => CountAsync(Pending, hotel), count => count == 0, Token);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM dining.outbox_messages WHERE tenant_id = @t AND status = 'Failed'", hotel));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM dining.outbox_messages WHERE tenant_id = @t AND type = 'dining.order-delivered' AND last_error IS NOT NULL", hotel)); // not even one retry
    }

    private Task<long> CountAsync(string sql, StayHotel hotel, params (string Name, object Value)[] parameters) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, sql, Token, [("t", hotel.Hotel.Tenant.TenantId.Value), .. parameters]);
}
