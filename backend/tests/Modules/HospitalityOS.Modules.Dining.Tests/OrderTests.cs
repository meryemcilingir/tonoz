using System.Net;
using HospitalityOS.IntegrationTests;
using static HospitalityOS.Modules.Dining.Tests.DiningTestKit;

namespace HospitalityOS.Modules.Dining.Tests;

/// <summary>Task 3.4: placing orders (D1, D2, D5), the kitchen and runner steps (D4) and the break attempts on them.</summary>
public sealed class OrderTests(PostgresFixture database)
{
    [Fact]
    public async Task D2_two_guests_ordering_the_last_portion_at_the_same_moment_only_one_succeeds_and_stock_never_goes_negative()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel, sandwiches: 1);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var guests = new List<HttpClient>();
        foreach (var room in rooms.Take(3))
        {
            guests.Add(await GuestAppAsync(hotel, (await InHouseAsync(hotel, room, $"Guest{room:N}"[..12])).Stay));
        }

        // Three guests tap "Order" for the last sandwich at the same moment.
        var attempts = await Task.WhenAll(guests.Select(guest => OrderAsync(guest, menu, menu.Sandwich)));

        Assert.Single(attempts, attempt => attempt.Status == HttpStatusCode.Created);
        Assert.All(attempts.Where(attempt => attempt.Status != HttpStatusCode.Created), attempt => Assert.Equal("dining.sold_out", attempt.Code));
        Assert.Equal(0, await StockAsync(database, menu.SandwichStock));
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM dining.orders o JOIN dining.order_lines l ON l.order_id = o.id WHERE l.menu_item_id = @i", Token, ("i", menu.Sandwich)));

        // The menu now says sold out; the database itself refuses a negative quantity.
        var shown = (await guests[1].GetJsonAsync("/api/guest/dining/menu", Token)).Body.GetProperty("outlets")[0].GetProperty("sections")[0].GetProperty("items")[0];
        Assert.False(shown.GetProperty("available").GetBoolean());
        var negative = await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => SqlHelpers.ScalarAsync<int>(
            database.SuperuserConnectionString, "UPDATE dining.stock_items SET quantity_on_hand = -1 WHERE id = @id RETURNING quantity_on_hand", Token, ("id", menu.SandwichStock)));
        Assert.Equal("23514", negative.SqlState);
        foreach (var guest in guests)
        {
            guest.Dispose();
        }
    }

    [Fact]
    public async Task D5_D1_the_server_prices_from_the_menu_ignores_client_prices_and_a_replayed_order_is_placed_once()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel, sandwiches: 5);
        using var guest = await GuestAppAsync(hotel, (await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0])).Stay);
        var key = Guid.NewGuid().ToString("N");
        var tampered = new
        {
            outletId = menu.OutletId,
            lines = new[] { new { menuItemId = menu.Sandwich, quantity = 2, unitPrice = new { amount = "0.01", currency = "EUR" }, price = "0.01" } },
            total = new { amount = "0.02", currency = "EUR" },
            language = "en",
        };

        var placed = await guest.PostJsonAsync("/api/guest/dining/orders", tampered, Token, key);
        var replayed = await guest.PostJsonAsync("/api/guest/dining/orders", tampered, Token, key);

        Assert.True(placed.Status == HttpStatusCode.Created, placed.ToString());
        Assert.Equal("29.0000", placed.Body.GetProperty("total").GetProperty("amount").GetString());
        Assert.Equal("14.5000", placed.Body.GetProperty("lines")[0].GetProperty("unitPrice").GetProperty("amount").GetString());
        Assert.Equal(Id(placed.Body), Id(replayed.Body)); // D1
        Assert.Equal(3, await StockAsync(database, menu.SandwichStock)); // reserved once
        Assert.Equal(29.0000m, await SqlHelpers.ScalarAsync<decimal>(database.SuperuserConnectionString, "SELECT total_amount FROM dining.orders WHERE id = @id", Token, ("id", Id(placed.Body))));
    }

    [Fact]
    public async Task Break_a_guest_cannot_order_for_another_room_stay_or_tenant_nor_with_an_old_token_after_check_out()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var (stay, _) = await InHouseAsync(hotel, rooms[0]);
        var (neighbour, _) = await InHouseAsync(hotel, rooms[1], "Neighbour");
        using var guest = await GuestAppAsync(hotel, stay);
        using var other = await GuestAppAsync(hotel, neighbour);

        // A body naming the neighbour's stay and room: the order is still the guest's own (stay and room come from the token).
        var smuggled = await guest.PostJsonAsync(
            "/api/guest/dining/orders",
            new { outletId = menu.OutletId, stayId = neighbour, roomId = rooms[1], lines = new[] { new { menuItemId = menu.Soup, quantity = 1 } } },
            Token,
            Guid.NewGuid().ToString("N"));
        Assert.True(smuggled.Status == HttpStatusCode.Created, smuggled.ToString());
        Assert.Equal(stay, await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT stay_id FROM dining.orders WHERE id = @id", Token, ("id", Id(smuggled.Body))));
        Assert.Equal(rooms[0], await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT room_id FROM dining.orders WHERE id = @id", Token, ("id", Id(smuggled.Body))));

        // The neighbour neither sees nor cancels it.
        Assert.Empty((await other.GetJsonAsync("/api/guest/dining/orders", Token)).Body.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostJsonAsync($"/api/guest/dining/orders/{Id(smuggled.Body)}/cancellation", new { }, Token)).Status);

        // Another tenant's outlet does not exist for this guest.
        var otherHotel = await database.StayHotelAsync(Token);
        var foreignMenu = await MenuAsync(otherHotel);
        Assert.Equal(HttpStatusCode.NotFound, (await OrderAsync(guest, foreignMenu, foreignMenu.Soup)).Status);
        Assert.Equal("dining.item_unavailable", (await guest.PostJsonAsync(
            "/api/guest/dining/orders", new { outletId = menu.OutletId, lines = new[] { new { menuItemId = foreignMenu.Soup, quantity = 1 } } }, Token, Guid.NewGuid().ToString("N"))).Code);

        // After check-out the old token can do nothing.
        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Guid.NewGuid().ToString("N"))).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await OrderAsync(guest, menu, menu.Soup)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetJsonAsync("/api/guest/dining/orders", Token)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetJsonAsync("/api/guest/dining/menu", Token)).Status);
    }

    [Fact]
    public async Task D4_invalid_status_jumps_are_refused_and_the_runner_cannot_do_the_kitchens_steps()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        using var guest = await GuestAppAsync(hotel, (await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0])).Stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        using var runner = await database.SignInAsync(hotel.Hotel.Tenant, "SRV", Token);
        var order = Id((await OrderAsync(guest, menu, menu.Soup)).Body);

        // Delivered or picked up straight from Placed: refused, also for the kitchen.
        Assert.Equal("dining.invalid_order_transition", (await StepAsync(kitchen, order, "delivery")).Code);
        Assert.Equal("dining.invalid_order_transition", (await StepAsync(kitchen, order, "pickup")).Code);

        // The runner may not accept, reject or mark a ticket ready (orders.prepare: KIT and FBM).
        Assert.Equal(HttpStatusCode.Forbidden, (await StepAsync(runner, order, "acceptance")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await StepAsync(runner, order, "rejection")).Status);
        var ticket = Id((await StaffOrderAsync(kitchen, order)).GetProperty("tickets")[0]);
        Assert.Equal(HttpStatusCode.Forbidden, (await runner.PostJsonAsync($"/api/dining/tickets/{ticket}/ready", new { }, Token)).Status);

        // A ticket cannot be ready before it started, nor started before the order was accepted.
        Assert.Equal("dining.invalid_order_transition", (await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/start", new { }, Token)).Code);
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "acceptance")).Status);
        Assert.Equal("dining.invalid_order_transition", (await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/ready", new { }, Token)).Code);

        // The guest may cancel only until it is accepted (D4).
        Assert.Equal("dining.invalid_order_transition", (await guest.PostJsonAsync($"/api/guest/dining/orders/{order}/cancellation", new { }, Token)).Code);

        await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/start", new { }, Token);
        Assert.Equal("dining.invalid_order_transition", (await StepAsync(kitchen, order, "cancellation")).Code); // staff: until Preparing
        Assert.Equal(HttpStatusCode.OK, (await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/ready", new { }, Token)).Status);
        Assert.Equal("Ready", await StatusAsync(database, order));

        // The runner picks up and delivers; the kitchen still may deliver when needed.
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(runner, order, "pickup")).Status);
        Assert.Equal("dining.invalid_order_transition", (await StepAsync(runner, order, "pickup")).Code);
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "delivery")).Status);
        Assert.Equal("Delivered", await StatusAsync(database, order));
        Assert.Equal("dining.invalid_order_transition", (await StepAsync(kitchen, order, "cancellation")).Code);
    }

    [Fact]
    public async Task D2_an_item_switched_off_while_it_is_in_a_cart_cannot_be_ordered_and_the_menu_shows_it_unavailable()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        using var guest = await GuestAppAsync(hotel, (await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0])).Stay);
        using var manager = await database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token);
        Assert.True((await guest.GetJsonAsync("/api/guest/dining/menu", Token)).Body.GetProperty("outlets")[0].GetProperty("sections")[0].GetProperty("items")[1].GetProperty("available").GetBoolean());

        // The soup is in the guest's cart; the kitchen switches it off before the guest taps "Order".
        Assert.Equal(HttpStatusCode.OK, (await manager.PutJsonAsync($"/api/dining/menu-items/{menu.Soup}/availability", new { available = false }, Token)).Status);
        var refused = await guest.PostJsonAsync(
            "/api/guest/dining/orders",
            new { outletId = menu.OutletId, lines = new[] { new { menuItemId = menu.Sandwich, quantity = 1 }, new { menuItemId = menu.Soup, quantity = 1 } } },
            Token,
            Guid.NewGuid().ToString("N"));

        Assert.Equal("dining.item_unavailable", refused.Code);
        Assert.Equal(10, await StockAsync(database, menu.SandwichStock)); // nothing reserved for the refused order
        var soup = (await guest.GetJsonAsync("/api/guest/dining/menu", Token)).Body.GetProperty("outlets")[0].GetProperty("sections")[0].GetProperty("items")[1];
        Assert.False(soup.GetProperty("available").GetBoolean());
        Assert.Equal(HttpStatusCode.Created, (await OrderAsync(guest, menu, menu.Sandwich)).Status);

        // Only the F&B manager switches items (menu.manage); the kitchen and the runner do not.
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await kitchen.PutJsonAsync($"/api/dining/menu-items/{menu.Soup}/availability", new { available = true }, Token)).Status);
    }

    [Fact]
    public async Task Business_date_an_order_placed_before_the_night_audit_and_delivered_after_it_keeps_its_date_and_is_charged_on_the_new_day()
    {
        var hotel = await database.StayHotelAsync(Token);
        var menu = await MenuAsync(hotel);
        var (stay, _) = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);
        var placed = await OrderAsync(guest, menu, menu.Sandwich, 2);
        var order = Id(placed.Body);
        var day = (await hotel.Desk.GetJsonAsync("/api/business-day", Token)).Body.GetProperty("date").GetString()!;

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        var next = (await hotel.Desk.GetJsonAsync("/api/business-day", Token)).Body.GetProperty("date").GetString()!;
        Assert.NotEqual(day, next);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<string?>(database.SuperuserConnectionString, "SELECT date::text FROM billing.business_dates WHERE property_id = @p", Token, ("p", hotel.Hotel.Tenant.PropertyId.Value)),
            date => date == next,
            Token);

        await ReadyAsync(kitchen, order);
        await StepAsync(kitchen, order, "pickup");
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "delivery")).Status);

        // The order keeps the day it was placed on; the folio charge lands on the open day (D3), naming the order's date.
        Assert.Equal(day, (await StaffOrderAsync(kitchen, order)).GetProperty("businessDate").GetString());
        var charge = await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<string?>(database.SuperuserConnectionString, "SELECT business_date::text || '|' || description || '|' || amount::text FROM billing.folio_entries WHERE source_type = 'DiningOrder' AND source_id = @o", Token, ("o", order.ToString())),
            value => value is not null,
            Token);
        Assert.Equal($"{next}|Room service {day}|29.0000", charge);
    }
}
