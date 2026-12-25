using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.Dining.Tests;

/// <summary>The menu a test works with: one outlet, one section, a stocked club sandwich and an unstocked soup.</summary>
internal sealed record TestMenu(Guid OutletId, Guid SectionId, Guid Sandwich, Guid Soup, Guid SandwichStock);

/// <summary>Shared steps of the Dining tests: a menu, in-house guests with the guest app, orders and the staff roles.</summary>
internal static class DiningTestKit
{
    private static readonly string[] _sandwichAllergens = ["Gluten", "Eggs", "Milk"];
    private static readonly string[] _soupAllergens = ["Celery"];

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Room service with a club sandwich (EUR 14.50, Gluten/Eggs/Milk, <paramref name="sandwiches"/> in stock, low at 2) and a soup (EUR 9).</summary>
    public static async Task<TestMenu> MenuAsync(StayHotel hotel, int sandwiches = 10, int acceptTimeoutMinutes = 15)
    {
        using var manager = await hotel.Database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token, api: hotel.Api);
        var outlet = await manager.PostJsonAsync("/api/dining/outlets", new { code = "ROOM-SERVICE", name = new { en = "Room service", de = "Zimmerservice" }, acceptTimeoutMinutes }, Token);
        Assert.True(outlet.Status == HttpStatusCode.Created, outlet.ToString());
        var section = await manager.PostJsonAsync($"/api/dining/outlets/{Id(outlet.Body)}/sections", new { name = new { en = "Mains", de = "Hauptgerichte" }, sortOrder = 1 }, Token);
        Assert.True(section.Status == HttpStatusCode.Created, section.ToString());
        var stock = await manager.PostJsonAsync("/api/dining/stock-items", new { name = "Club sandwich", unit = "portion", quantity = sandwiches, lowThreshold = 2 }, Token);
        Assert.True(stock.Status == HttpStatusCode.Created, stock.ToString());
        var sandwich = await manager.PostJsonAsync(
            "/api/dining/menu-items",
            new
            {
                sectionId = Id(section.Body),
                name = new { en = "Club sandwich", de = "Club-Sandwich" },
                description = new { en = "Chicken, bacon, egg" },
                price = new { amount = "14.50", currency = "EUR" },
                allergens = _sandwichAllergens,
                station = "Kitchen",
                stockItemId = Id(stock.Body),
                sortOrder = 1,
            },
            Token);
        Assert.True(sandwich.Status == HttpStatusCode.Created, sandwich.ToString());
        var soup = await manager.PostJsonAsync(
            "/api/dining/menu-items",
            new { sectionId = Id(section.Body), name = new { en = "Tomato soup" }, price = new { amount = "9.00", currency = "EUR" }, allergens = _soupAllergens, station = "Kitchen", sortOrder = 2 },
            Token);
        Assert.True(soup.Status == HttpStatusCode.Created, soup.ToString());
        return new TestMenu(Id(outlet.Body), Id(section.Body), Id(sandwich.Body), Id(soup.Body), Id(stock.Body));
    }

    /// <summary>A booking for today in <paramref name="room"/>, checked in; returns the stay and its reservation.</summary>
    public static async Task<(Guid Stay, Guid Reservation)> InHouseAsync(StayHotel hotel, Guid room, string lastName = "Hopper")
    {
        var booking = await hotel.ArrivalAsync(room, nights: 3, lastName: lastName, cancellationToken: Token);
        var stay = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(stay.Status == HttpStatusCode.Created, stay.ToString());
        return (stay.Body.GetProperty("id").GetGuid(), booking.ReservationId);
    }

    /// <summary>The guest app of the stay: a check-in QR token exchanged for a guest JWT (ADR-0022).</summary>
    public static async Task<HttpClient> GuestAppAsync(StayHotel hotel, Guid stay, ApiFactory? api = null)
    {
        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        Assert.True(qr.Status == HttpStatusCode.OK, qr.ToString());
        var url = qr.Body.GetProperty("url").GetString()!;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        var client = (api ?? hotel.Api).CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        var session = await client.PostJsonAsync("/api/guest/sessions", new { token }, Token);
        Assert.True(session.Status == HttpStatusCode.OK, session.ToString());
        return client.WithBearer(session.Body.GetProperty("accessToken").GetString()!);
    }

    public static Task<ApiResponse> OrderAsync(HttpClient guest, TestMenu menu, Guid item, int quantity = 1, string? key = null) =>
        guest.PostJsonAsync("/api/guest/dining/orders", new { outletId = menu.OutletId, lines = new[] { new { menuItemId = item, quantity } }, language = "en" }, Token, key ?? Guid.NewGuid().ToString("N"));

    public static Task<ApiResponse> StepAsync(HttpClient staff, Guid order, string step) =>
        staff.PostJsonAsync($"/api/dining/orders/{order}/{step}", new { }, Token);

    public static async Task<JsonElement> StaffOrderAsync(HttpClient staff, Guid order)
    {
        var list = await staff.GetJsonAsync("/api/dining/orders", Token);
        Assert.True(list.Status == HttpStatusCode.OK, list.ToString());
        return list.Body.EnumerateArray().Single(item => Id(item) == order);
    }

    /// <summary>Accept, start and finish every ticket: the order is <c>Ready</c>.</summary>
    public static async Task ReadyAsync(HttpClient kitchen, Guid order)
    {
        Assert.Equal(HttpStatusCode.OK, (await StepAsync(kitchen, order, "acceptance")).Status);
        foreach (var ticket in (await StaffOrderAsync(kitchen, order)).GetProperty("tickets").EnumerateArray().Select(Id).ToList())
        {
            Assert.Equal(HttpStatusCode.OK, (await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/start", new { }, Token)).Status);
            Assert.Equal(HttpStatusCode.OK, (await kitchen.PostJsonAsync($"/api/dining/tickets/{ticket}/ready", new { }, Token)).Status);
        }
    }

    public static Task<int> StockAsync(PostgresFixture database, Guid stockItem) =>
        SqlHelpers.ScalarAsync<int>(database.SuperuserConnectionString, "SELECT quantity_on_hand FROM dining.stock_items WHERE id = @id", Token, ("id", stockItem));

    public static Task<string> StatusAsync(PostgresFixture database, Guid order) =>
        SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT status FROM dining.orders WHERE id = @id", Token, ("id", order));

    /// <summary>The guest profile of a reservation (Guests links the booker at booking, ADR-0025).</summary>
    public static async Task<Guid> GuestOfAsync(StayHotel hotel, Guid reservationId)
    {
        var response = await hotel.Desk.GetJsonAsync($"/api/guests/by-reservation/{reservationId}", Token);
        Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
        return response.Body.GetProperty("id").GetGuid();
    }

    /// <summary>Records a food allergy (front office) and waits until Guests knows the guest's stay (its history, from check-in).</summary>
    public static async Task FoodAllergyAsync(StayHotel hotel, Guid guest, string text, string? allergen)
    {
        var response = await hotel.Desk.PostJsonAsync($"/api/guests/{guest}/preferences", new { category = "Allergy", allergyTag = "Food", value = text, allergen }, Token);
        Assert.True(response.Status == HttpStatusCode.Created, response.ToString());
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(hotel.Database.SuperuserConnectionString, "SELECT count(*) FROM guests.stay_history WHERE guest_id = @g", Token, ("g", guest)),
            count => count > 0,
            Token);
    }

    public static Guid Id(JsonElement body) => body.GetProperty("id").GetGuid();

    /// <summary>
    /// A host on its own clock (accept timeout, retention): its jobs and every timestamp of its commands follow
    /// <paramref name="clock"/>. It does not process the outbox (it would consume other tests' events at the wrong time).
    /// </summary>
    public static async Task<ApiFactory> ClockedApiAsync(PostgresFixture database, FakeClock clock)
    {
        var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        return api;
    }

    /// <summary>One run of a property job for one property, as the scheduler runs it (own scope, tenant context, unit of work).</summary>
    public static async Task<BuildingBlocks.Results.Result> RunJobAsync(ApiFactory api, SeededTenant tenant, ICommand<BuildingBlocks.Results.Result> command)
    {
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, Token);
    }

    public static async Task<IReadOnlyList<JsonElement>> EventsForAsync(PostgresFixture database, SeededTenant tenant, string eventType, Guid orderId) =>
        [.. (await database.EventsAsync("dining", eventType, tenant.TenantId, Token)).Where(payload => payload.GetProperty("orderId").GetGuid() == orderId)];

    public static FakeClock ClockAtRunTime() => new(TestClock.Now);
}
