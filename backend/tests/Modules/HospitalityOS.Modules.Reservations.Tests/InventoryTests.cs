using System.Net;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Reservations.Tests;

/// <summary>
/// Task 1.3: inventory rows for a 730-day horizon, created from PropertySetup's events, physical count following room
/// changes (with conflicts when reality breaks R1), and the daily job that extends the horizon.
/// </summary>
public sealed class InventoryTests(PostgresFixture database)
{
    private static readonly string[] _noFeatures = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Room_type_and_rooms_created_through_the_api_get_730_nights_that_count_active_rooms()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = await database.SignInAsync(tenant, "GM", Token);
        await client.PutJsonAsync("/api/property-settings", Settings(), Token);
        var (floor, type) = await CreateTypeAsync(client, "DBL");
        await CreateRoomAsync(client, "101", floor, type);
        await CreateRoomAsync(client, "102", floor, type);
        var today = RateSeed.LocalToday();

        var night = await Eventually.UntilAsync(
            () => InventoryApi.NightAsync(client, today, Token),
            nights => nights.TryGetValue("DBL", out var dbl) && dbl.GetProperty("physical").GetInt32() == 2,
            Token);
        var lastNight = await InventoryApi.NightAsync(client, today.AddDays(729), Token);
        var beyond = await InventoryApi.NightAsync(client, today.AddDays(730), Token);

        Assert.Equal(2, night["DBL"].GetProperty("available").GetInt32());
        Assert.Equal(2, lastNight["DBL"].GetProperty("physical").GetInt32());
        Assert.Empty(beyond);
        Assert.Equal(730L, await InventoryApi.RowCountAsync(database, type, Token));
    }

    [Fact]
    public async Task F8_a_room_type_added_after_midnight_before_the_night_audit_is_sold_for_the_business_date()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = await database.SignInAsync(tenant, "GM", Token);
        await client.PutJsonAsync("/api/property-settings", Settings(), Token);

        // After midnight, before the night audit: Reservations' copy of the business date is still yesterday (owner, 2026-12-29).
        var businessDate = RateSeed.LocalToday().AddDays(-1);
        await InventoryApi.ExecuteAsync(
            database,
            "INSERT INTO reservations.business_dates (property_id, tenant_id, date) VALUES (@p, @t, @d)",
            Token,
            ("p", tenant.PropertyId.Value),
            ("t", tenant.TenantId.Value),
            ("d", businessDate));
        var (floor, type) = await CreateTypeAsync(client, "DBL");
        await CreateRoomAsync(client, "101", floor, type);

        var night = await Eventually.UntilAsync(
            () => InventoryApi.NightAsync(client, businessDate, Token),
            nights => nights.TryGetValue("DBL", out var dbl) && dbl.GetProperty("physical").GetInt32() == 1,
            Token);

        Assert.Equal(1, night["DBL"].GetProperty("available").GetInt32());
        Assert.Equal(730L, await InventoryApi.RowCountAsync(database, type, Token)); // the horizon starts at the business date
    }

    [Fact]
    public async Task Inventory_appears_once_the_property_is_configured()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = await database.SignInAsync(tenant, "GM", Token);
        var (floor, type) = await CreateTypeAsync(client, "DBL");
        await CreateRoomAsync(client, "101", floor, type);
        await Task.Delay(TimeSpan.FromSeconds(1), Token); // events are processed; no "today" exists yet

        var before = await InventoryApi.RowCountAsync(database, type, Token);
        await client.PutJsonAsync("/api/property-settings", Settings(), Token);
        var after = await Eventually.UntilAsync(() => InventoryApi.RowCountAsync(database, type, Token), count => count == 730, Token);

        Assert.Equal(0L, before);
        Assert.Equal(730L, after);
    }

    [Fact]
    public async Task Physical_count_follows_deactivation_and_type_changes_from_today_on_only()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = await database.SignInAsync(tenant, "GM", Token);
        await client.PutJsonAsync("/api/property-settings", Settings(), Token);
        var (floor, dbl) = await CreateTypeAsync(client, "DBL");
        var (_, ste) = await CreateTypeAsync(client, "STE", floor);
        var room101 = await CreateRoomAsync(client, "101", floor, dbl);
        var room102 = await CreateRoomAsync(client, "102", floor, dbl);
        var today = RateSeed.LocalToday();
        await Eventually.UntilAsync(() => InventoryApi.NightAsync(client, today, Token), nights => nights.TryGetValue("DBL", out var row) && row.GetProperty("physical").GetInt32() == 2, Token);

        // A night in the past keeps its history: the sync only touches today and later.
        await InventoryApi.ExecuteAsync(
            database,
            "INSERT INTO reservations.room_type_inventory (tenant_id, room_type_id, date, property_id, physical_count, out_of_order, sold, blocked, overbooking_limit) VALUES (@t, @type, @date, @p, 2, 0, 1, 0, 0)",
            Token,
            ("t", tenant.TenantId.Value),
            ("type", dbl),
            ("date", today.AddDays(-1)),
            ("p", tenant.PropertyId.Value));

        await client.DeleteJsonAsync($"/api/rooms/{room101}", Token);
        await client.PutJsonAsync($"/api/rooms/{room102}", new { number = "102", floorId = floor, roomTypeId = ste, features = _noFeatures, isActive = true }, Token);
        var night = await Eventually.UntilAsync(
            () => InventoryApi.NightAsync(client, today.AddDays(100), Token),
            nights => nights["DBL"].GetProperty("physical").GetInt32() == 0 && nights["STE"].GetProperty("physical").GetInt32() == 1,
            Token);
        var yesterday = await InventoryApi.NightAsync(client, today.AddDays(-1), Token);

        Assert.Equal(0, night["DBL"].GetProperty("physical").GetInt32());
        Assert.Equal(1, night["STE"].GetProperty("physical").GetInt32());
        Assert.Equal(2, yesterday["DBL"].GetProperty("physical").GetInt32());
    }

    [Fact]
    public async Task R1_reality_wins_deactivating_a_sold_room_applies_and_raises_a_conflict()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = await database.SignInAsync(tenant, "GM", Token);
        await client.PutJsonAsync("/api/property-settings", Settings(), Token);
        var (floor, dbl) = await CreateTypeAsync(client, "DBL");
        var room = await CreateRoomAsync(client, "101", floor, dbl);
        await CreateRoomAsync(client, "102", floor, dbl);
        var today = RateSeed.LocalToday();
        await Eventually.UntilAsync(() => InventoryApi.NightAsync(client, today, Token), nights => nights.TryGetValue("DBL", out var row) && row.GetProperty("physical").GetInt32() == 2, Token);
        var soldOut = today.AddDays(10);
        await InventoryApi.ExecuteAsync(
            database,
            "UPDATE reservations.room_type_inventory SET sold = 2 WHERE room_type_id = @type AND date = @date",
            Token,
            ("type", dbl),
            ("date", soldOut));

        await client.DeleteJsonAsync($"/api/rooms/{room}", Token);
        var events = await Eventually.UntilAsync(
            () => database.EventsAsync("reservations", "reservations.inventory-conflict-detected", tenant.TenantId, Token),
            found => found.Count > 0,
            Token);
        var night = await InventoryApi.NightAsync(client, soldOut, Token);

        var conflict = Assert.Single(events);
        Assert.Equal(dbl, conflict.GetProperty("roomTypeId").GetGuid());
        Assert.Equal([soldOut.ToString("O", System.Globalization.CultureInfo.InvariantCulture)], conflict.GetProperty("dates").EnumerateArray().Select(date => date.GetString()));
        Assert.Equal("PhysicalCountReduced", conflict.GetProperty("reason").GetString());
        Assert.Equal(1, night["DBL"].GetProperty("physical").GetInt32());
        Assert.Equal(-1, night["DBL"].GetProperty("available").GetInt32());
    }

    [Fact]
    public async Task Deleting_an_unused_room_type_removes_its_inventory()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = await database.SignInAsync(tenant, "GM", Token);
        await client.PutJsonAsync("/api/property-settings", Settings(), Token);
        var (_, type) = await CreateTypeAsync(client, "DBL");
        await Eventually.UntilAsync(() => InventoryApi.RowCountAsync(database, type, Token), count => count == 730, Token);

        var deleted = await client.DeleteJsonAsync($"/api/room-types/{type}", Token);
        var rows = await Eventually.UntilAsync(() => InventoryApi.RowCountAsync(database, type, Token), count => count == 0, Token);

        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        Assert.Equal(0L, rows);
    }

    [Fact]
    public async Task Daily_job_extends_the_horizon_in_each_tenant_as_the_application_role()
    {
        var hotelA = await database.SeedHotelAsync(await database.CreateTenantAsync(Token), Token);
        var hotelB = await database.SeedHotelAsync(await database.CreateTenantAsync(Token), Token);
        var today = RateSeed.LocalToday();
        foreach (var hotel in new[] { hotelA, hotelB })
        {
            // Yesterday's horizon: only today … today + 728 exist, the last night is missing.
            await InventoryApi.ExecuteAsync(
                database,
                """
                INSERT INTO reservations.room_type_inventory (tenant_id, room_type_id, date, property_id, physical_count, out_of_order, sold, blocked, overbooking_limit)
                SELECT @t, @type, day::date, @p, 2, 0, 0, 0, 0 FROM generate_series(@from::date, @to::date, interval '1 day') AS day
                """,
                Token,
                ("t", hotel.Tenant.TenantId.Value),
                ("type", hotel.Type("DBL").Id),
                ("p", hotel.Tenant.PropertyId.Value),
                ("from", today),
                ("to", today.AddDays(728)));
        }

        var failures = await database.Api.Services.GetRequiredService<PropertyJobRunner>().RunAsync(Token);

        Assert.Equal(0, failures[ReservationsJobName]);
        Assert.Equal(730L, await InventoryApi.RowCountAsync(database, hotelA.Type("DBL").Id, Token));
        Assert.Equal(730L, await InventoryApi.RowCountAsync(database, hotelB.Type("DBL").Id, Token));
        var tenantOfNewRow = await SqlHelpers.ScalarAsync<Guid>(
            database.SuperuserConnectionString,
            "SELECT tenant_id FROM reservations.room_type_inventory WHERE room_type_id = @type AND date = @date",
            Token,
            ("type", hotelB.Type("DBL").Id),
            ("date", today.AddDays(729)));
        Assert.Equal(hotelB.Tenant.TenantId.Value, tenantOfNewRow);
    }

    private const string ReservationsJobName = "reservations.inventory-horizon";

    private static object Settings() => new
    {
        timeZoneId = "Europe/Istanbul",
        currency = "EUR",
        checkInTime = "14:00:00",
        checkOutTime = "12:00:00",
        defaultLanguage = "en",
        languages = _noFeatures,
        inspectionRequired = false,
        roomChargeAllowed = true,
        reversalLimit = "100",
    };

    private static async Task<(Guid Floor, Guid Type)> CreateTypeAsync(HttpClient client, string code, Guid? floor = null)
    {
        floor ??= (await client.PostJsonAsync("/api/floors", new { number = 1, name = "First" }, Token)).Body.GetProperty("id").GetGuid();
        var type = await client.PostJsonAsync("/api/room-types", new { code, name = code, baseOccupancy = 1, maxOccupancy = 2, amenities = _noFeatures }, Token);
        Assert.True(type.Status == HttpStatusCode.Created, type.ToString());
        return (floor.Value, type.Body.GetProperty("id").GetGuid());
    }

    private static async Task<Guid> CreateRoomAsync(HttpClient client, string number, Guid floor, Guid type)
    {
        var room = await client.PostJsonAsync("/api/rooms", new { number, floorId = floor, roomTypeId = type, features = _noFeatures }, Token);
        Assert.True(room.Status == HttpStatusCode.Created, room.ToString());
        return room.Body.GetProperty("id").GetGuid();
    }
}
