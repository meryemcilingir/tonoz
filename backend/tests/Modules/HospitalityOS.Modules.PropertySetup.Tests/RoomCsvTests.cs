using System.Net;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.PropertySetup.Tests;

/// <summary>Task 5.9: rooms as CSV — export, a checked import (all or nothing) with a report per line, the created rooms' events.</summary>
public sealed class RoomCsvTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rooms_export_and_import_with_a_validation_report_all_or_nothing()
    {
        var hotel = await database.SeedHotelAsync(await database.CreateTenantAsync(Token), Token); // DBL ×2 on floor 1: 101, 102
        var manager = await database.SignInAsync(hotel.Tenant, "GM", Token);

        var export = await manager.GetAsync("/api/rooms/export", Token);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var text = await export.Content.ReadAsStringAsync(Token);
        Assert.StartsWith("number,floor,roomType,features,active\r\n101,1,DBL,,true\r\n102,1,DBL,,true", text, StringComparison.Ordinal);

        // Line 2 is fine, 3 takes an existing number, 4 a floor and a type that do not exist, 5 repeats line 2: nothing is written.
        const string Bad = "number,floor,roomType,features\n201,1,DBL,sea view;balcony\n101,1,DBL,\n202,9,XYZ,\n201,1,DBL,\n";
        var refused = await manager.PostJsonAsync("/api/rooms/import?dryRun=false", new { csv = Bad }, Token);
        Assert.True(refused.Status == HttpStatusCode.OK, refused.ToString());
        Assert.Equal((4, 1, 0), (refused.Body.GetProperty("rows").GetInt32(), refused.Body.GetProperty("valid").GetInt32(), refused.Body.GetProperty("written").GetInt32()));
        Assert.Equal(
            [(3, "number"), (4, "floor"), (4, "roomType"), (5, "number")],
            refused.Body.GetProperty("errors").EnumerateArray().Select(error => (error.GetProperty("line").GetInt32(), error.GetProperty("column").GetString())));

        const string Good = "number,floor,roomType,features\n201,1,DBL,sea view;balcony\n202,1,DBL,\n";
        var check = await manager.PostJsonAsync("/api/rooms/import", new { csv = Good }, Token); // dryRun by default
        Assert.Equal((2, 0, true), (check.Body.GetProperty("valid").GetInt32(), check.Body.GetProperty("written").GetInt32(), check.Body.GetProperty("dryRun").GetBoolean()));
        var imported = await manager.PostJsonAsync("/api/rooms/import?dryRun=false", new { csv = Good }, Token);
        Assert.Equal(2, imported.Body.GetProperty("written").GetInt32());

        var rooms = await manager.GetJsonAsync("/api/rooms", Token);
        Assert.Contains(rooms.Body.EnumerateArray(), room => room.GetProperty("number").GetString() == "201" && room.GetProperty("features").GetArrayLength() == 2);
        Assert.Equal(2, (await database.EventsAsync("property", "property.room-changed", hotel.Tenant.TenantId, Token)).Count);

        var unreadable = await manager.PostJsonAsync("/api/rooms/import", new { csv = "a;b\n1;2" }, Token);
        Assert.Equal("unreadable", Assert.Single(unreadable.Body.GetProperty("errors").EnumerateArray()).GetProperty("code").GetString());
        var reception = await database.SignInAsync(hotel.Tenant, "REC", Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.GetAsync("/api/rooms/export", Token)).StatusCode);
    }
}
