using System.Net;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Notifications.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.Modules.Notifications.Tests;

/// <summary>
/// The open-items rebuild (owner, 2026-12-26; ADR-0031 amendment): requests, orders, late charges and work orders that
/// exist in their modules but whose events Notifications never saw — rows written straight into the owning modules'
/// tables, as before task 3.9 — appear in the handover after the rebuild, and a second run changes no row.
/// </summary>
public sealed class OpenItemsRebuildTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rebuild_lists_items_created_before_the_read_model_existed_and_running_it_twice_changes_nothing()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var otherRoom = hotel.Hotel.Type("DBL").RoomIds[1];
        var booking = await hotel.ArrivalAsync(room, cancellationToken: Token);
        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(checkedIn.Status == HttpStatusCode.Created, checkedIn.ToString());
        var stay = checkedIn.Body.GetProperty("id").GetGuid();
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM billing.folios WHERE stay_id = @s", Token, ("s", stay)),
            count => count > 0,
            Token);
        var folio = await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT id FROM billing.folios WHERE stay_id = @s", Token, ("s", stay));

        // Written straight into the owning modules (no events): what existed before the read model.
        var request = await database.SeedServiceRequestAsync(hotel.Hotel, room, stay, Token);
        var order = (await database.SeedDiningAsync(hotel.Hotel, room, stay, Token)).OrderId;
        var lateCharge = await database.SeedLateChargeAsync(hotel.Hotel, stay, folio, Token);
        var (workOrder, _) = await database.SeedMaintenanceAsync(hotel.Hotel, otherRoom, hotel.Today.AddDays(60), Token);
        var seeded = new[] { request, order, lateCharge, workOrder };

        // An item the read model believes open although its module has finished it (its closing event lost): closed.
        var stale = Guid.CreateVersion7();
        await InsertOpenItemAsync(hotel, "WorkOrder", stale);

        var before = await Open(hotel);
        Assert.DoesNotContain(before, item => seeded.Contains(item.SourceId));

        await RebuildAsync(hotel);

        var after = await Open(hotel);
        Assert.All(seeded, id => Assert.Contains(after, item => item.SourceId == id));
        Assert.DoesNotContain(after, item => item.SourceId == stale);
        var rows = await RowsAsync(hotel);
        Assert.Equal("Request", rows.Single(row => row.SourceId == request).Kind);
        Assert.Equal("Other", rows.Single(row => row.SourceId == request).Detail);
        Assert.Equal(12m, rows.Single(row => row.SourceId == order).Amount);
        Assert.Equal("FoodAndBeverage", rows.Single(row => row.SourceId == lateCharge).Detail);
        Assert.Equal("High", rows.Single(row => row.SourceId == workOrder).Detail);
        Assert.All(rows.Where(row => row.SourceId == request || row.SourceId == order), row => Assert.False(string.IsNullOrEmpty(row.RoomNumber)));

        // The handover endpoint lists them as well, room and kind as the events would have given.
        var listed = await hotel.Desk.GetJsonAsync("/api/handovers/open-items", Token);
        Assert.Equal(HttpStatusCode.OK, listed.Status);
        Assert.All(seeded, id => Assert.Contains(listed.Body.EnumerateArray(), item => item.GetProperty("sourceId").GetGuid() == id));

        // Idempotent: a second run leaves every row exactly as it was.
        await RebuildAsync(hotel);
        Assert.Equal(rows, await RowsAsync(hotel));
        hotel.Desk.Dispose();
    }

    private static async Task RebuildAsync(StayHotel hotel)
    {
        // One property, as the process mode runs it for each (PropertyJobRunner): the application role in that tenant.
        await using var scope = hotel.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RebuildOpenItems(), Token);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
    }

    private async Task<List<OpenItemRow>> Open(StayHotel hotel) => [.. (await RowsAsync(hotel)).Where(row => row.ClosedAt is null)];

    private async Task<List<OpenItemRow>> RowsAsync(StayHotel hotel)
    {
        var rows = new List<OpenItemRow>();
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            "SELECT id, kind, source_id, room_number, detail, amount, opened_at, closed_at FROM notifications.open_items WHERE property_id = @p ORDER BY id",
            connection);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            rows.Add(new OpenItemRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetGuid(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetDecimal(5),
                reader.GetFieldValue<DateTimeOffset>(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return rows;
    }

    private async Task InsertOpenItemAsync(StayHotel hotel, string kind, Guid sourceId)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            "INSERT INTO notifications.open_items (id, tenant_id, property_id, kind, source_id, room_number, detail, amount, currency, opened_at, closed_at) VALUES (@id, @t, @p, @k, @s, NULL, 'Normal', NULL, NULL, @now, NULL)",
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("k", kind);
        command.Parameters.AddWithValue("s", sourceId);
        command.Parameters.AddWithValue("now", Testing.Time.TestClock.Now);
        await command.ExecuteNonQueryAsync(Token);
    }

    private sealed record OpenItemRow(Guid Id, string Kind, Guid SourceId, string? RoomNumber, string? Detail, decimal? Amount, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt);
}
