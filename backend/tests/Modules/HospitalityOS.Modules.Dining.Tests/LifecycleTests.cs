using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Dining.Features;
using static HospitalityOS.Modules.Dining.Tests.DiningTestKit;

namespace HospitalityOS.Modules.Dining.Tests;

/// <summary>
/// Task 3.4 around an order: the accept timeout, the allergy snapshot (kitchen ticket, guest warning, retention, erasure),
/// delivery to the folio, low stock, and check-out with open orders.
/// </summary>
public sealed class LifecycleTests(PostgresFixture database)
{
    [Fact]
    public async Task Accept_timeout_an_order_nobody_accepts_is_rejected_after_the_outlets_minutes_once_and_its_stock_returns()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var hotel = await database.StayHotelAsync(Token, api: api);
        var menu = await MenuAsync(hotel, sandwiches: 3, acceptTimeoutMinutes: 15);
        using var guest = await GuestAppAsync(hotel, (await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0])).Stay, api);
        var order = Id((await OrderAsync(guest, menu, menu.Sandwich, 2)).Body);
        Assert.Equal(1, await StockAsync(database, menu.SandwichStock));

        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.True((await RunJobAsync(api, hotel.Hotel.Tenant, new RejectUnacceptedOrders())).IsSuccess);
        Assert.Equal("Placed", await StatusAsync(database, order));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True((await RunJobAsync(api, hotel.Hotel.Tenant, new RejectUnacceptedOrders())).IsSuccess);
        Assert.True((await RunJobAsync(api, hotel.Hotel.Tenant, new RejectUnacceptedOrders())).IsSuccess); // idempotent

        Assert.Equal("Rejected", await StatusAsync(database, order));
        Assert.Equal(3, await StockAsync(database, menu.SandwichStock));
        var rejected = Assert.Single(await EventsForAsync(database, hotel.Hotel.Tenant, "dining.order-status-changed", order));
        Assert.Equal("NotAccepted", rejected.GetProperty("reason").GetString());

        // The guest sees why, in their own app (the text is the app's, in the guest's language).
        var mine = Assert.Single((await guest.GetJsonAsync("/api/guest/dining/orders", Token)).Body.EnumerateArray());
        Assert.Equal("Rejected", mine.GetProperty("status").GetString());
        Assert.Equal("NotAccepted", mine.GetProperty("endReason").GetString());

        // A guest cancelling before the kitchen accepted also gets the stock back.
        var second = Id((await OrderAsync(guest, menu, menu.Sandwich)).Body);
        Assert.Equal(2, await StockAsync(database, menu.SandwichStock));
        Assert.Equal(HttpStatusCode.OK, (await guest.PostJsonAsync($"/api/guest/dining/orders/{second}/cancellation", new { }, Token)).Status);
        Assert.Equal(3, await StockAsync(database, menu.SandwichStock));
    }

    [Fact]
    public async Task Allergies_the_kitchen_ticket_shows_every_food_allergy_in_full_never_the_name_and_the_menu_warns_the_guest()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        var (stay, reservation) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0], "Lovelace");
        var guestId = await GuestOfAsync(hotel, reservation);
        await FoodAllergyAsync(hotel, guestId, "Severe milk allergy (anaphylaxis)", "Milk");
        await FoodAllergyAsync(hotel, guestId, "Kiwi", "Other");
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        using var runner = await database.SignInAsync(hotel.Hotel.Tenant, "SRV", Token);

        // The menu warns about the sandwich (Milk) — a coded allergy, not a hint. "Other" cannot be matched and is not listed.
        var menuView = (await guest.GetJsonAsync("/api/guest/dining/menu", Token)).Body;
        var mine = Assert.Single(menuView.GetProperty("myAllergens").EnumerateArray());
        Assert.Equal("Milk", mine.GetProperty("allergen").GetString());
        Assert.False(mine.GetProperty("hint").GetBoolean());

        // The order is still allowed; the ticket carries both allergies in full, the room number, and no name.
        var order = Id((await OrderAsync(guest, menu, menu.Sandwich)).Body);
        foreach (var staff in new[] { kitchen, runner })
        {
            var view = await StaffOrderAsync(staff, order);
            var raw = view.GetRawText();
            var allergies = view.GetProperty("allergies").GetProperty("allergies").EnumerateArray().Select(item => item.GetProperty("text").GetString()).ToList();
            Assert.Equal(["Severe milk allergy (anaphylaxis)", "Kiwi"], allergies);
            Assert.Equal(hotel.Hotel.RoomNumber(hotel.Hotel.Type("DBL").RoomIds[0]), view.GetProperty("roomNumber").GetString());
            Assert.DoesNotContain("Lovelace", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Hopper", raw, StringComparison.OrdinalIgnoreCase);
        }

        // The kitchen still cannot read the guest profile (GU2): only the ticket shows the allergies.
        Assert.Equal(HttpStatusCode.Forbidden, (await kitchen.GetJsonAsync($"/api/guests/{guestId}", Token)).Status);

        // Erasure clears the snapshot at once (ADR-0027 §2).
        Assert.Equal(HttpStatusCode.NoContent, (await hotel.Manager.PostJsonAsync($"/api/guests/{guestId}/erasure", new { }, Token)).Status);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<bool>(database.SuperuserConnectionString, "SELECT allergy_snapshot IS NULL FROM dining.orders WHERE id = @id", Token, ("id", order)),
            cleared => cleared,
            Token);
        Assert.Equal(JsonValueKind.Null, (await StaffOrderAsync(kitchen, order)).GetProperty("allergies").ValueKind);
    }

    [Fact]
    public async Task Retention_the_allergy_snapshot_is_cleared_30_days_after_delivery_not_before()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var hotel = await database.StayHotelAsync(Token, api: api);
        var menu = await MenuAsync(hotel);
        var (stay, reservation) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        await FoodAllergyAsync(hotel, await GuestOfAsync(hotel, reservation), "Peanuts", "Peanuts");
        using var guest = await GuestAppAsync(hotel, stay, api);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token, api: api);
        var order = Id((await OrderAsync(guest, menu, menu.Soup)).Body);
        await ReadyAsync(kitchen, order);
        await StepAsync(kitchen, order, "pickup");
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "delivery")).Status);
        Task<bool> ClearedAsync() => SqlHelpers.ScalarAsync<bool>(database.SuperuserConnectionString, "SELECT allergy_snapshot IS NULL FROM dining.orders WHERE id = @id", Token, ("id", order));
        Assert.False(await ClearedAsync());

        clock.Advance(TimeSpan.FromDays(29));
        Assert.True((await RunJobAsync(api, hotel.Hotel.Tenant, new ClearOldAllergySnapshots())).IsSuccess);
        Assert.False(await ClearedAsync());

        clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        Assert.True((await RunJobAsync(api, hotel.Hotel.Tenant, new ClearOldAllergySnapshots())).IsSuccess);
        Assert.True(await ClearedAsync());
        Assert.Equal("Delivered", await StatusAsync(database, order)); // the order itself stays (accounting)
    }

    [Fact]
    public async Task D3_delivery_charges_the_folio_once_and_low_stock_is_signalled_once_per_crossing()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel, sandwiches: 4);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        var order = Id((await OrderAsync(guest, menu, menu.Sandwich, 2)).Body); // 4 → 2: at the threshold
        await OrderAsync(guest, menu, menu.Sandwich); // 2 → 1: still low, no second signal

        var low = Assert.Single(await database.EventsAsync("dining", "dining.stock-low", hotel.Hotel.Tenant.TenantId, Token));
        Assert.Equal(2, low.GetProperty("quantity").GetInt32());

        // Nothing is charged before delivery (D3).
        await ReadyAsync(kitchen, order);
        await StepAsync(kitchen, order, "pickup");
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM billing.folio_entries WHERE source_id = @o", Token, ("o", order.ToString())));
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "delivery")).Status);
        var folio = await Eventually.UntilAsync(
            () => hotel.Desk.GetJsonAsync($"/api/folios?stayId={stay}", Token),
            response => response.Status == HttpStatusCode.OK && response.Body.GetProperty("entries").GetArrayLength() == 1,
            Token);
        Assert.Equal("29.0000", folio.Body.GetProperty("balance").GetProperty("amount").GetString());
        Assert.Equal("FoodAndBeverage", folio.Body.GetProperty("entries")[0].GetProperty("category").GetString());

        // The F&B manager is told about the low stock.
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = 'stock-low'", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count > 0,
            Token);
    }

    [Fact]
    public async Task Check_out_with_open_orders_cancels_them_returns_unprepared_stock_and_records_prepared_food_as_an_unbilled_loss()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel, sandwiches: 5);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        using var manager = await database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token);
        var accepted = Id((await OrderAsync(guest, menu, menu.Sandwich, 2)).Body);
        var preparing = Id((await OrderAsync(guest, menu, menu.Soup)).Body);
        await StepAsync(kitchen, accepted, "acceptance");
        await StepAsync(kitchen, preparing, "acceptance");
        var ticket = Id((await StaffOrderAsync(kitchen, preparing)).GetProperty("tickets")[0]);
        await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/start", new { }, Token);

        // The check-out dialog's warning reads the stay's open orders (orders.view, reception).
        var open = await hotel.Desk.GetJsonAsync($"/api/dining/orders?stayId={stay}&open=true", Token);
        Assert.Equal(2, open.Body.GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Guid.NewGuid().ToString("N"))).Status);
        await Eventually.UntilAsync(() => StatusAsync(database, preparing), status => status == "Cancelled", Token);
        Assert.Equal("Cancelled", await StatusAsync(database, accepted));
        Assert.Equal(5, await StockAsync(database, menu.SandwichStock)); // not prepared: back in stock

        var losses = (await manager.GetJsonAsync("/api/dining/losses", Token)).Body;
        var loss = Assert.Single(losses.EnumerateArray());
        Assert.Equal(preparing, Id(loss));
        Assert.Equal("GuestDeparted", loss.GetProperty("endReason").GetString());
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM billing.folio_entries WHERE source_type = 'DiningOrder' AND source_id IN (@a, @b)", Token, ("a", accepted.ToString()), ("b", preparing.ToString())));
        Assert.Equal(HttpStatusCode.Forbidden, (await kitchen.GetJsonAsync("/api/dining/losses", Token)).Status);
    }
}
